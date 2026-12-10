using Auth.Server.Agents;

namespace Auth.IntegrationTests;

/// <summary>
/// Spec 0023 → Name rule (Amendment A8, proposed): no format, surrogate, private-use or unassigned character, no default-ignorable code
/// point, and at least one letter or digit. Every invisible character is built from its code point, never typed into this file.
/// </summary>
public sealed class ClientNameRuleTests
{
    private static string Cp(int codePoint) => char.ConvertFromUtf32(codePoint);

    public static TheoryData<string> Refused =>
    [
        Cp(0x200B),                       // zero width space
        Cp(0x3164) + Cp(0x3164),          // Hangul filler, twice
        "Notes " + Cp(0xE0041),           // a tag character
        Cp(0xFEFF),                       // byte order mark
        Cp(0x200C) + Cp(0x200D),          // joiners only
        "No" + Cp(0x200C) + "tes",        // ZWNJ between Latin letters
        "Notes" + Cp(0x200D),             // a trailing ZWJ
        Cp(0x200D) + "Notes",             // a leading ZWJ
        "Notes" + Cp(0x200D) + Cp(0x0928),  // ZWJ next to ASCII
        Cp(0x0928) + Cp(0x200D) + "Notes",  // ZWJ next to ASCII, the other side
        Cp(0x0928) + Cp(0x200C) + Cp(0x200C) + Cp(0x0928),  // doubled
        "Notes" + Cp(0xFE0F),             // variation selector 16 after a letter
        "Notes " + Cp(0x1F468) + Cp(0x200C) + Cp(0x1F469),   // ZWNJ between two emoji
        "a" + Cp(0x0301) + Cp(0x200D) + "b",                 // ASCII letter, mark, ZWJ, ASCII letter
        "a" + Cp(0x0301) + Cp(0x200C) + "b",                 // the same with ZWNJ
        "Notes " + Cp(0x2764) + Cp(0xFE00),  // another variation selector after a symbol
        Cp(0x115F) + Cp(0x1160),          // choseong and jungseong fillers
        Cp(0xFFA0),                       // halfwidth Hangul filler
        Cp(0x2060) + Cp(0x2064),          // word joiner, invisible plus
        Cp(0x00AD),                       // soft hyphen
        Cp(0x034F),                       // combining grapheme joiner
        Cp(0xFE0F),                       // variation selector 16 alone
        Cp(0xE0100),                      // variation selector 17
        "Notes" + Cp(0x200B) + "agent",   // an invisible character inside a visible name
        "Notes" + Cp(0xE000),             // private use
        "Notes" + Cp(0xF0000),            // private use, plane 15
        "Notes" + Cp(0x0378),             // unassigned
        "Notes" + Cp(0x2065),             // unassigned and default ignorable
        "   ",                            // no letter or digit
        "-- ** --",                       // punctuation only
        "\u00A0",                         // no-break space only
    ];

    [Theory]
    [MemberData(nameof(Refused))]
    public void A_name_with_an_invisible_or_unassigned_character_or_without_a_letter_is_refused(string name) =>
        Assert.Null(ClientNameRule.Normalize(name));

    public static TheoryData<string> Accepted =>
    [
        "Notes agent",
        "Zażółć",
        "Agent 2",
        "7",
        "\u30A8\u30FC\u30B8\u30A7\u30F3\u30C8",   // Japanese letters
        "Notes - agent (beta)",
        Cp(0x0645) + Cp(0x06CC) + Cp(0x200C) + Cp(0x062E) + Cp(0x0648) + Cp(0x0627) + Cp(0x0647) + Cp(0x0645),   // Persian with a ZWNJ
        Cp(0x0915) + Cp(0x094D) + Cp(0x200D) + Cp(0x0937) + " agent",   // Devanagari ka, virama, ZWJ, ssa
        "Notes " + Cp(0x2764) + Cp(0xFE0F),                              // an emoji with variation selector 16
        "Notes " + Cp(0x1F468) + Cp(0x200D) + Cp(0x1F469),               // an emoji ZWJ sequence
        "Notes " + Cp(0x2764) + Cp(0xFE0F) + Cp(0x200D) + Cp(0x1F525),  // heart, selector, ZWJ, fire
    ];

    [Theory]
    [MemberData(nameof(Accepted))]
    public void A_visible_name_is_accepted_as_it_was(string name) =>
        Assert.Equal(name.Normalize(System.Text.NormalizationForm.FormC), ClientNameRule.Normalize(name));
}
