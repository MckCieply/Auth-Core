using System.Text;
using Auth.Server.Login;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Primitives;
using OpenIddict.Abstractions;
using OpenIddict.Server;
using OpenIddict.Server.AspNetCore;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Auth.Server.Agents;

/// <summary>
/// Spec 0023 → Token endpoint: claims /auth/oauth/token only, after McpTokenSwitch (which skips it while the feature is off) and before
/// JsonLoginRequestHandler. A form body of at most 8 KiB, no parameter twice, no cookie and no Authorization header read, two grant types.
/// </summary>
public sealed class OAuthFormRequestHandler : IOpenIddictServerHandler<OpenIddictServerEvents.ExtractTokenRequestContext>
{
    public const int MaxBodyBytes = 8 * 1024;

    private const string Refusal = "The body must be application/x-www-form-urlencoded, at most 8 KiB.";

    private static readonly string[] Allowed =
        ["grant_type", "code", "code_verifier", "redirect_uri", "client_id", "resource", "refresh_token", "scope"];

    public static OpenIddictServerHandlerDescriptor Descriptor { get; } =
        OpenIddictServerHandlerDescriptor.CreateBuilder<OpenIddictServerEvents.ExtractTokenRequestContext>()
            .AddFilter<OpenIddictServerAspNetCoreHandlerFilters.RequireHttpRequest>()
            .UseSingletonHandler<OAuthFormRequestHandler>()
            .SetOrder(JsonLoginRequestHandler.Descriptor.Order - 50)
            .SetType(OpenIddictServerHandlerType.Custom)
            .Build();

    public async ValueTask HandleAsync(OpenIddictServerEvents.ExtractTokenRequestContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var request = context.Transaction.GetHttpRequest()
            ?? throw new InvalidOperationException("The token endpoint was reached without an ASP.NET Core request.");
        if (!McpPaths.IsToken(request.Path))
        {
            return;
        }

        if (!HttpMethods.IsPost(request.Method)
            || !string.Equals(request.ContentType?.Split(';')[0].Trim(), "application/x-www-form-urlencoded", StringComparison.OrdinalIgnoreCase)
            || request.ContentLength is > MaxBodyBytes)
        {
            context.Reject(Errors.InvalidRequest, Refusal);
            return;
        }

        // The declared length is only a first look: the body is counted as it is read, so a chunked body or a lying length cannot pass the bound.
        var body = await ReadBoundedAsync(request.Body, context.CancellationToken);
        if (body is null)
        {
            context.Reject(Errors.InvalidRequest, Refusal);
            return;
        }

        Dictionary<string, StringValues> form;
        try
        {
            using var stream = new MemoryStream(body);
            form = await new FormReader(stream, Encoding.UTF8)
            {
                ValueCountLimit = 32,
                KeyLengthLimit = 64,
                ValueLengthLimit = MaxBodyBytes,
            }.ReadFormAsync(context.CancellationToken);
        }
        catch (InvalidDataException)
        {
            context.Reject(Errors.InvalidRequest, Refusal);
            return;
        }

        if (form.Any(p => p.Value.Count != 1))
        {
            context.Reject(Errors.InvalidRequest, "A parameter is given twice.");
            return;
        }

        var grantType = form.GetValueOrDefault("grant_type").ToString();
        if (grantType is not (GrantTypes.AuthorizationCode or GrantTypes.RefreshToken))
        {
            context.Reject(Errors.UnsupportedGrantType, "Only authorization_code and refresh_token are accepted here.");
            return;
        }

        if (string.IsNullOrEmpty(form.GetValueOrDefault("client_id").ToString()))
        {
            context.Reject(Errors.InvalidClient, "The client_id parameter is required.");
            return;
        }

        var parameters = new Dictionary<string, OpenIddictParameter>(StringComparer.Ordinal);
        foreach (var name in Allowed.Where(form.ContainsKey))
        {
            parameters[name] = form[name].ToString();
        }

        // A refresh may send its original scope again (RFC 6749 section 6). As the authorization endpoint does, drop offline_access and
        // the OpenID Connect names before OpenIddict compares the scope with the refresh token's; one that is empty after the drop is
        // absent, so the token carries the grant's full set. A scope of spaces only names nothing and is left for the endpoint to refuse.
        if (grantType is GrantTypes.RefreshToken && parameters.TryGetValue("scope", out var scope))
        {
            var kept = AgentScopes.WithoutDropped((string?)scope ?? string.Empty);
            if (kept is null)
            {
                parameters.Remove("scope");
            }
            else
            {
                parameters["scope"] = kept;
            }
        }

        context.Request = new OpenIddictRequest(parameters);
    }

    /// <summary>The whole body, or null when it holds more than <see cref="MaxBodyBytes"/> bytes (counted as read).</summary>
    private static async Task<byte[]?> ReadBoundedAsync(Stream source, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[2048];
        int read;
        while ((read = await source.ReadAsync(chunk, cancellationToken)) > 0)
        {
            buffer.Write(chunk, 0, read);
            if (buffer.Length > MaxBodyBytes)
            {
                return null;
            }
        }

        return buffer.ToArray();
    }
}
