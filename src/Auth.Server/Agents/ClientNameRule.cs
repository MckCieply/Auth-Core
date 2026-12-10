using System.Globalization;
using System.Text;
using Auth.Infrastructure.Persistence;

namespace Auth.Server.Agents;

/// <summary>
/// Spec 0023 → Name rule: 1 to 100 characters after NFC; no control character, no bidi control, no line break; also (Amendment A5) no
/// format, private-use or unassigned character, no default-ignorable code point, and at least one letter or digit. A character is a Unicode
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

        var visible = false;
        foreach (var rune in normalized.EnumerateRunes())
        {
            if (IsRefused(rune))
            {
                return null;
            }

            visible |= Rune.IsLetterOrDigit(rune);
        }

        // A name of spaces and punctuation shows as nothing useful on the consent screen and in the agent lists (pen test N2).
        if (!visible)
        {
            return null;
        }

        return normalized;
    }

    /// <summary>
    /// Control, format (the bidi marks, the joiners, the byte order mark, the tag characters), surrogate, private-use and unassigned
    /// characters, the line and paragraph separators, and the default-ignorable code points outside the format category: the Hangul fillers,
    /// the combining grapheme joiner, the Mongolian and Khmer invisibles and the variation selectors.
    /// </summary>
    private static bool IsRefused(Rune rune) =>
        Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.Surrogate
            or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator
        || rune.Value is 0x034F or (>= 0x115F and <= 0x1160) or (>= 0x17B4 and <= 0x17B5) or (>= 0x180B and <= 0x180F) or 0x3164
            or (>= 0xFE00 and <= 0xFE0F) or 0xFFA0 or (>= 0xE0100 and <= 0xE01EF);
}
