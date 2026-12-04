using Auth.IntegrationTests.Infrastructure;
using Auth.Server.ApiKeys;
using Microsoft.Extensions.Configuration;

namespace Auth.IntegrationTests;

/// <summary>Spec 0020 → Configuration: <c>Auth:ApiKeys:RefusalsPerMinute</c> (criterion 2).</summary>
public sealed class ApiKeySettingsTests(PostgresFixture postgres, KeyMaterialFixture keys)
{
    private static ApiKeySettings Load(string? value) =>
        ApiKeySettings.Load(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [ApiKeySettings.RefusalsPerMinuteKey] = value })
            .Build());

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Absent_or_blank_is_ten(string? value)
    {
        Assert.Equal(10, Load(value).RefusalsPerMinute);
    }

    [Theory]
    [InlineData("1", 1)]
    [InlineData("25", 25)]
    [InlineData(" 25 ", 25)]
    [InlineData("10000", 10000)]
    public void A_whole_number_from_one_to_ten_thousand_is_read(string value, int expected)
    {
        Assert.Equal(expected, Load(value).RefusalsPerMinute);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("10001")]
    [InlineData("-1")]
    [InlineData("+5")]
    [InlineData("1.5")]
    [InlineData("ten")]
    [InlineData("1e3")]
    public void Any_other_value_is_refused_naming_the_key(string value)
    {
        var ex = Assert.Throws<InvalidOperationException>(() => Load(value));

        Assert.Contains(ApiKeySettings.RefusalsPerMinuteKey, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_service_stops_at_start_for_a_bad_value()
    {
        await using var factory = new AuthAppFactory(postgres, keys).WithSetting(ApiKeySettings.RefusalsPerMinuteKey, "0");

        var ex = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        Assert.Contains(ApiKeySettings.RefusalsPerMinuteKey, ex.ToString(), StringComparison.Ordinal);
    }
}
