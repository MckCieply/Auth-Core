using Auth.Server.Agents;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.WebUtilities;

namespace Auth.IntegrationTests;

/// <summary>
/// The stored parameters of a pending request and the second arrival's comparison (spec 0023, authorization endpoint step 3): the three
/// methods the second arrival depends on, tested without a host (batch B, Task 12 Minors 3 and 4).
/// </summary>
public sealed class AuthorizeParametersTests
{
    private static QueryCollection QueryOf(string text) => new(QueryHelpers.ParseQuery(text));

    [Fact]
    public void Serialize_writes_the_oauth_parameters_in_the_order_of_names_whatever_the_order_sent()
    {
        var json = AuthorizeParameters.Serialize(QueryOf("?scope=s&state=b&resource=r&client_id=c&other=x"));

        Assert.Equal("""{"client_id":"c","state":"b","resource":"r","scope":"s"}""", json);
    }

    [Fact]
    public void A_value_with_spaces_and_an_ampersand_round_trips_and_is_the_same()
    {
        var query = QueryOf("?client_id=c&state=a%20b%26c");

        var stored = AuthorizeParameters.Serialize(query);

        Assert.Equal("""{"client_id":"c","state":"a b\u0026c"}""", stored);
        Assert.True(AuthorizeParameters.SameAs(stored, query));
    }

    [Fact]
    public void A_present_but_empty_value_is_not_a_missing_one()
    {
        var stored = AuthorizeParameters.Serialize(QueryOf("?client_id=c&state="));

        Assert.True(AuthorizeParameters.SameAs(stored, QueryOf("?client_id=c&state=")));
        Assert.False(AuthorizeParameters.SameAs(stored, QueryOf("?client_id=c")));
    }

    [Theory]
    [InlineData("?client_id=c&state=a", "?client_id=c&state=a&approval=t", true)]
    [InlineData("?client_id=c&state=a", "?client_id=c&state=A&approval=t", false)]
    [InlineData("?client_id=c&state=a", "?client_id=c&approval=t", false)]
    [InlineData("?client_id=c", "?client_id=c&state=a&approval=t", false)]
    [InlineData("?client_id=c&state=a", "?client_id=c&state=a&state=a&approval=t", false)]
    [InlineData("?client_id=c&state=a", "?client_id=c&state=a&response_mode=fragment&approval=t", false)]
    [InlineData("?client_id=c&state=a", "?client_id=c&state=a&nonce=n&approval=t", false)]
    public void The_second_arrival_has_the_stored_parameters_and_the_ticket_and_nothing_else(string first, string second, bool same)
    {
        var stored = AuthorizeParameters.Serialize(QueryOf(first));

        Assert.Equal(same, AuthorizeParameters.SameAs(stored, QueryOf(second)));
    }
}
