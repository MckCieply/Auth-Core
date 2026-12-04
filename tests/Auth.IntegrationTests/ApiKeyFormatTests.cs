using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Auth.Server.ApiKeys;

namespace Auth.IntegrationTests;

/// <summary>Spec 0020 → The key (criteria 3 and 5).</summary>
public sealed partial class ApiKeyFormatTests
{
    [GeneratedRegex("^authcore_[a-z0-9]{16}_[A-Za-z0-9]{43}$")]
    private static partial Regex Pattern();

    [Fact]
    public void A_new_key_matches_the_pattern_and_names_its_id()
    {
        var issued = ApiKeyFormat.NewKey();

        Assert.Matches(Pattern(), issued.Key);
        Assert.Equal(69, issued.Key.Length);
        Assert.Equal("authcore_" + issued.Id + "_", issued.Key[..26]);
        Assert.True(ApiKeyFormat.TryParse(issued.Key, out var id));
        Assert.Equal(issued.Id, id);
    }

    [Fact]
    public void Ten_thousand_keys_share_no_id_and_no_secret_and_draw_from_the_whole_alphabets()
    {
        const int count = 10_000;
        var issued = Enumerable.Range(0, count).Select(_ => ApiKeyFormat.NewKey()).ToList();
        var secrets = issued.Select(k => k.Key[26..]).ToList();

        Assert.Equal(count, issued.Select(k => k.Id).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(count, secrets.Distinct(StringComparer.Ordinal).Count());
        Assert.All(secrets, s => Assert.Equal(43, s.Length));

        // 430,000 draws from 62 characters: about 6,935 each. Every character appears, none far from its share.
        var counts = secrets.SelectMany(s => s).GroupBy(c => c).ToDictionary(g => g.Key, g => g.Count());
        Assert.Equal(ApiKeyFormat.SecretAlphabet.Order().ToArray(), counts.Keys.Order().ToArray());
        Assert.Equal(62, counts.Count);
        var expected = count * 43 / 62.0;
        Assert.All(counts.Values, n => Assert.InRange(n, expected * 0.9, expected * 1.1));

        var idCharacters = issued.SelectMany(k => k.Id).Distinct().Order().ToArray();
        Assert.Equal(ApiKeyFormat.IdAlphabet.Order().ToArray(), idCharacters);
    }

    public static TheoryData<string?> NotKeys()
    {
        var good = ApiKeyFormat.NewKey().Key;
        return new TheoryData<string?>
        {
            (string?)null,
            "",
            good[..68],
            good + "a",
            " " + good[1..],
            good[..68] + " ",
            "authkore_" + good[9..],
            "AUTHCORE_" + good[9..],
            good[..9] + "A" + good[10..],          // an upper-case letter in the id
            good[..25] + "-" + good[26..],         // the separator
            good[..30] + "-" + good[31..],         // a character outside the secret's alphabet
            good[..30] + "_" + good[31..],
            "Bearer " + good,
        };
    }

    [Theory]
    [MemberData(nameof(NotKeys))]
    public void Anything_else_is_malformed(string? text)
    {
        Assert.False(ApiKeyFormat.TryParse(text, out var id));
        Assert.Null(id);
    }

    [Fact]
    public void The_hash_is_the_sha256_of_the_whole_key()
    {
        var key = ApiKeyFormat.NewKey().Key;

        Assert.Equal(SHA256.HashData(Encoding.UTF8.GetBytes(key)), ApiKeyFormat.Hash(key));
        Assert.Equal(32, ApiKeyFormat.DummyHash.Length);
        Assert.False(ApiKeyFormat.TryParse("authcore_" + ApiKeyFormat.ImpossibleId + "_" + key[26..], out _));
    }

    [Fact]
    public void The_timestamp_is_utc_to_the_second()
    {
        var time = new DateTimeOffset(2026, 12, 10, 19, 0, 5, 678, TimeSpan.FromHours(1));

        Assert.Equal("2026-12-10T18:00:05Z", ApiKeyFormat.Timestamp(time));
    }
}
