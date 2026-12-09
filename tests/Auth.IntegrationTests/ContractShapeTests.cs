using System.Net;
using System.Text;
using Auth.IntegrationTests.Infrastructure;

namespace Auth.IntegrationTests;

/// <summary>The byte-for-byte pin helper of plan 0023 (Task 1): what it writes for a secret member (minor batch, Task 1).</summary>
public sealed class ContractShapeTests
{
    private static async Task<string> ShapeAsync(string json)
    {
        using var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        return await ContractShape.OfAsync(response);
    }

    [Fact]
    public async Task A_secret_member_is_written_as_its_kind_never_as_its_value()
    {
        var shape = await ShapeAsync("""{"access_token":"abc","expires_in":600}""");

        Assert.EndsWith("""{"access_token":<string>,"expires_in":600}""", shape, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{"refresh_token":{"value":"abc","list":["def"]}}""", """{"refresh_token":{"value":<string>,"list":[<string>]}}""")]
    [InlineData("""{"id_token":["abc",{"inner":"def"}]}""", """{"id_token":[<string>,{"inner":<string>}]}""")]
    public async Task A_secret_member_that_holds_an_object_or_an_array_is_masked_all_the_way_down(string json, string expected)
    {
        Assert.EndsWith(expected, await ShapeAsync(json), StringComparison.Ordinal);
    }
}
