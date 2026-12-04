using System.Globalization;

namespace Auth.Server.ApiKeys;

/// <summary>
/// The settings of API keys that are read at start (spec 0020 → Configuration). The verifier secret is not here: it is read only while the
/// manifest turns keys on (<see cref="ApiKeyFeature"/>).
/// </summary>
public sealed record ApiKeySettings(int RefusalsPerMinute)
{
    public const string VerifierSecretKey = "Auth:ApiKeys:VerifierSecret";
    public const string RefusalsPerMinuteKey = "Auth:ApiKeys:RefusalsPerMinute";

    public const int DefaultRefusalsPerMinute = 10;
    public const int MaxRefusalsPerMinute = 10_000;

    /// <summary>Wrong or missing verifier secrets one caller may send in a sliding minute (spec 0020 → Verification, step 4). Fixed.</summary>
    public const int WrongVerifierPerMinute = 10;

    /// <summary>Blank is the default; any other value that is not a whole number from 1 to 10000 stops the start, naming the key.</summary>
    public static ApiKeySettings Load(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var text = configuration[RefusalsPerMinuteKey];
        if (string.IsNullOrWhiteSpace(text))
        {
            return new ApiKeySettings(DefaultRefusalsPerMinute);
        }

        if (!int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var value) || value is < 1 or > MaxRefusalsPerMinute)
        {
            throw new InvalidOperationException(
                $"Configuration value '{RefusalsPerMinuteKey}' must be a whole number from 1 to {MaxRefusalsPerMinute.ToString(CultureInfo.InvariantCulture)}, or blank for {DefaultRefusalsPerMinute.ToString(CultureInfo.InvariantCulture)}.");
        }

        return new ApiKeySettings(value);
    }
}
