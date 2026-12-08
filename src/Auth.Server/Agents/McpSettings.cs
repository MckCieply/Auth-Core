using Auth.Server.Email;

namespace Auth.Server.Agents;

/// <summary>
/// Spec 0023 → Configuration: the MCP servers' canonical URIs and the consumer app's consent screen. Read only while the manifest turns the
/// feature on. A missing or broken value leaves the feature off and names the key (<see cref="ProblemKey"/>), never the value.
/// </summary>
public sealed record McpSettings(IReadOnlyList<string> Resources, Uri? ConsentUrl, string? ProblemKey, string? ProblemRule)
{
    public const string ResourcesKey = "Auth:Mcp:Resources";
    public const string ConsentUrlKey = "Auth:App:FrontendUrls:AgentConsent";
    public const int MaxResources = 10;

    public static McpSettings NotRead { get; } = new([], null, null, null);

    public bool Complete => ProblemKey is null;

    public static McpSettings Load(IConfiguration configuration, bool isDevelopment, string issuer, string audience)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(issuer);
        ArgumentNullException.ThrowIfNull(audience);

        Uri? consent;
        try
        {
            // Plan 0023, M9: the frontend-URL rules throw; here a broken value turns the feature off instead of stopping the start.
            consent = MailSettingsLoader.OptionalFrontendUrl(configuration, ConsentUrlKey, isDevelopment);
        }
        catch (InvalidOperationException)
        {
            return Problem(ConsentUrlKey, "must be an absolute URL without credentials or a fragment");
        }

        if (consent is null)
        {
            return Problem(ConsentUrlKey, "is missing");
        }

        if (!Uri.TryCreate(issuer, UriKind.Absolute, out var issuerUri)
            || !string.Equals(consent.GetLeftPart(UriPartial.Authority), issuerUri.GetLeftPart(UriPartial.Authority), StringComparison.Ordinal))
        {
            return Problem(ConsentUrlKey, "must have the origin of Auth:Tokens:Issuer");
        }

        var resources = configuration.GetSection(ResourcesKey).GetChildren()
            .OrderBy(c => int.TryParse(c.Key, out var index) ? index : int.MaxValue)
            .Select(c => c.Value ?? "")
            .ToList();
        if (resources.Count is 0 or > MaxResources)
        {
            return Problem(ResourcesKey, $"must list 1 to {MaxResources} URIs");
        }

        var trimmedIssuer = issuer.TrimEnd('/');
        foreach (var resource in resources)
        {
            if (!ResourceUris.IsConfigurable(resource, isDevelopment))
            {
                return Problem(ResourcesKey, isDevelopment
                    ? "must hold absolute https URIs (http only for localhost or 127.0.0.1) in normalized form, without a query, fragment, user info or trailing slash"
                    : "must hold absolute https URIs in normalized form, without a query, fragment, user info or trailing slash");
            }

            if (resource == audience || resource == trimmedIssuer || trimmedIssuer.StartsWith(resource + "/", StringComparison.Ordinal))
            {
                return Problem(ResourcesKey, "must not equal Auth:Tokens:Audience, the issuer or a prefix of the issuer");
            }
        }

        if (resources.Distinct(StringComparer.Ordinal).Count() != resources.Count)
        {
            return Problem(ResourcesKey, "must not list a URI twice");
        }

        return new McpSettings(resources, consent, null, null);
    }

    private static McpSettings Problem(string key, string rule) => new([], null, key, rule);
}
