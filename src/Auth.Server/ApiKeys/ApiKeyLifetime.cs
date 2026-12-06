using System.Globalization;

namespace Auth.Server.ApiKeys;

/// <summary>
/// A key's lifetime in days, as typed (spec 0020) or as the digits of a JSON number (spec 0021): digits only, no sign, from 1 to the
/// manifest's <c>max_lifetime_days</c>. A number too large for any integer is refused, not an error.
/// </summary>
internal static class ApiKeyLifetime
{
    public static bool TryParse(string text, int max, out int days)
    {
        ArgumentNullException.ThrowIfNull(text);

        days = 0;
        if (!long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value) || value < 1 || value > max)
        {
            return false;
        }

        days = (int)value;
        return true;
    }
}
