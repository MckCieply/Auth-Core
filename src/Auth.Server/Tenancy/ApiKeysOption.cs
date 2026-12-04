namespace Auth.Server.Tenancy;

/// <summary>
/// The block <c>api_keys</c> of the manifest (spec 0020 → Manifest): whether companies' programs may use API keys, and the longest
/// lifetime the operator may give one. Absent, empty or <c>enabled: false</c> is <see cref="Off"/>.
/// </summary>
public sealed record ApiKeysOption(bool Enabled, int MaxLifetimeDays)
{
    public const int DefaultMaxLifetimeDays = 90;

    /// <summary>The largest <c>max_lifetime_days</c> a manifest may set.</summary>
    public const int LifetimeCeilingDays = 365;

    public static ApiKeysOption Off { get; } = new(false, DefaultMaxLifetimeDays);
}
