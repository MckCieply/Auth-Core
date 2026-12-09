namespace Auth.Server.Tenancy;

/// <summary>
/// The block <c>mcp</c> of the manifest (spec 0023 → The manifest block): whether agents may connect, and which ways of registering
/// themselves clients may use. Absent, empty or <c>enabled: false</c> is <see cref="Off"/>.
/// </summary>
public sealed record McpOption(bool Enabled, bool SelfRegistration, bool DynamicRegistration)
{
    public static McpOption Off { get; } = new(false, true, true);
}
