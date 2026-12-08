using System.Text;
using Auth.Infrastructure.Persistence;

namespace Auth.Server.Agents;

/// <summary>
/// Spec 0023 → Name rule: 1 to 100 characters after NFC; no control character, no bidi control, no line break. A character is a Unicode
/// code point, which is what PostgreSQL's <c>character varying</c> counts, so every name this rule accepts fits the column.
/// </summary>
public static class ClientNameRule
{
    public static string? Normalize(string? name)
    {
        if (name is null)
        {
            return null;
        }

        string normalized;
        try
        {
            normalized = name.Normalize(NormalizationForm.FormC);
        }
        catch (ArgumentException)
        {
            return null;   // a lone surrogate
        }

        var length = normalized.EnumerateRunes().Count();
        if (length < 1 || length > AgentClient.NameMaxLength)
        {
            return null;
        }

        foreach (var c in normalized)
        {
            if (char.IsControl(c) || c is '\u2028' or '\u2029' or '\u200e' or '\u200f' or '\u061c' or (>= '\u202a' and <= '\u202e') or (>= '\u2066' and <= '\u2069'))
            {
                return null;
            }
        }

        return normalized;
    }
}
