using System.Text.Json.Serialization;

namespace Auth.Server.Agents;

public sealed record ConsentClient(string Id, string Name, string Method, string? VerifiedHost, string RedirectHost, bool Local);

public sealed record ConsentCompany(string OrgId, string Name, string Kind, bool Current, IReadOnlyList<string> Holds);

public sealed record ConsentRequestView(
    ConsentClient Client, string Resource, IReadOnlyList<string> RequestedPermissions, IReadOnlyList<ConsentCompany> Companies, DateTimeOffset ExpiresAt);

/// <summary>The body of approve. Named explicitly: the body is read here, not by the minimal API binder.</summary>
public sealed record ConsentApproval(
    [property: JsonPropertyName("org_id")] string? OrgId,
    [property: JsonPropertyName("permissions")] IReadOnlyList<string>? Permissions);

public sealed record ConsentRedirect(string RedirectTo);
