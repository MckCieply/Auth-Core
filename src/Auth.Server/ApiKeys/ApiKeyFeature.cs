using System.Security.Cryptography;
using System.Text;
using Auth.Server.Tenancy;
using Microsoft.Extensions.Primitives;

namespace Auth.Server.ApiKeys;

/// <summary>
/// Whether API keys are on (the manifest's block, spec 0020 → Manifest) and whether the verification endpoint can work (the verifier
/// secret, spec 0020 → Configuration). The secret is read the first time it is needed and only while keys are on; the manifest is set
/// before the host serves and never changes in a running process, so the answer never changes either.
/// </summary>
public sealed partial class ApiKeyFeature(ManifestHolder holder, IConfiguration configuration, ILogger<ApiKeyFeature> logger)
{
    private readonly Lock _gate = new();
    private bool _started;
    private byte[]? _secretHash;

    /// <summary>The manifest turns API keys on.</summary>
    public bool Enabled => holder.Current.ApiKeys.Enabled;

    /// <summary>Keys are on and the verifier secret is valid: the verification endpoint answers.</summary>
    public bool Available
    {
        get
        {
            Start();
            return _secretHash is not null;
        }
    }

    /// <summary>Reads the secret once, when keys are on, and logs a warning naming the setting (never its value) when it is not valid.</summary>
    public void Start()
    {
        lock (_gate)
        {
            if (_started)
            {
                return;
            }

            _started = true;
            if (!Enabled)
            {
                return;
            }

            var secret = configuration[ApiKeySettings.VerifierSecretKey];
            if (IsValidSecret(secret))
            {
                _secretHash = SHA256.HashData(Encoding.ASCII.GetBytes(secret!));
            }
            else
            {
                LogSecretNotSet(logger, ApiKeySettings.VerifierSecretKey);
            }
        }
    }

    /// <summary>
    /// Whether the request carries <c>Auth-Core-Verifier</c> exactly once with the secret. Both sides are hashed first, so the comparison
    /// takes the same time whatever the length of what was sent.
    /// </summary>
    public bool VerifierMatches(StringValues header)
    {
        if (!Available || header.Count != 1 || header[0] is not { } presented)
        {
            return false;
        }

        return CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(presented)), _secretHash);
    }

    /// <summary>At least 32 characters, at least 16 distinct, printable ASCII without spaces.</summary>
    public static bool IsValidSecret(string? secret) =>
        secret is { Length: >= 32 }
        && secret.All(c => c is >= '!' and <= '~')
        && secret.Distinct().Count() >= 16;

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "API keys are on in the manifest, but {Key} is not set to a valid secret (at least 32 printable characters, 16 distinct): the verification endpoint answers 503 until it is.")]
    private static partial void LogSecretNotSet(ILogger logger, string key);
}
