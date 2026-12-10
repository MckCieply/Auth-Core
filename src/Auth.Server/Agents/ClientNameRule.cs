using System.Globalization;
using System.Text;
using Auth.Infrastructure.Persistence;

namespace Auth.Server.Agents;

/// <summary>
/// Spec 0023 → Name rule: 1 to 100 characters after NFC; no control character, no bidi control, no line break; also (Amendment A8) no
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

        var runes = normalized.EnumerateRunes().ToList();
        var visible = false;
        for (var i = 0; i < runes.Count; i++)
        {
            var rune = runes[i];
            if (IsRefused(rune) && !IsAllowedInContext(runes, i))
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
    /// Two exemptions from <see cref="IsRefused"/>, by context. U+200C and U+200D (Persian, the Indic scripts) only between two non-ASCII
    /// letters, where a non-ASCII mark may stand directly before the joiner (the Indic virama); U+200D alone (emoji sequences) also between
    /// two <c>OtherSymbol</c> characters; U+FE0E and U+FE0F
    /// only directly after an <c>OtherSymbol</c> (the emoji case). A joiner may follow such a selector. Elsewhere they stay refused.
    /// </summary>
    private static bool IsAllowedInContext(List<Rune> runes, int i)
    {
        var value = runes[i].Value;
        if (value is 0xFE0E or 0xFE0F)
        {
            return i > 0 && IsSymbol(runes[i - 1]);
        }

        if (value is not (0x200C or 0x200D) || i == 0 || i == runes.Count - 1)
        {
            return false;
        }

        var before = runes[i - 1];
        if (before.Value is 0xFE0E or 0xFE0F && i > 1)
        {
            before = runes[i - 2];   // the symbol the selector belongs to
        }

        var after = runes[i + 1];
        return (IsNonAsciiLetter(after) && (IsNonAsciiLetter(before) || IsMark(before))) || (value == 0x200D && IsSymbol(before) && IsSymbol(after));
    }

    private static bool IsNonAsciiLetter(Rune rune) => rune.Value > 0x7F && Rune.IsLetter(rune);

    private static bool IsMark(Rune rune) =>
        rune.Value > 0x7F && Rune.GetUnicodeCategory(rune) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark;

    private static bool IsSymbol(Rune rune) => Rune.GetUnicodeCategory(rune) == UnicodeCategory.OtherSymbol;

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
