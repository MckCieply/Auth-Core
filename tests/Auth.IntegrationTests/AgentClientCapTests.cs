using System.Net;
using Auth.Infrastructure.Persistence;
using Auth.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023, criterion 11 (caps): 20 unredeemed clients per /32 or /64, 1,000 in all; 503 with Retry-After 3600.</summary>
public sealed class AgentClientCapTests(PostgresFixture postgres, KeyMaterialFixture keys) : AuditTestBase(postgres, keys)
{
    [Fact]
    public async Task The_twenty_first_registration_from_one_address_is_503_and_another_address_still_registers()
    {
        Factory.WithMcp();

        for (var i = 0; i < 20; i++)
        {
            var (ok, _) = await AgentFlows.RegisterAsync(Client, address: "203.0.113.7");
            Assert.Equal(HttpStatusCode.Created, ok.StatusCode);
        }

        var (refused, json) = await AgentFlows.RegisterAsync(Client, address: "203.0.113.7");
        var (other, _) = await AgentFlows.RegisterAsync(Client, address: "198.51.100.9");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, refused.StatusCode);
        Assert.Equal("3600", refused.Headers.RetryAfter!.ToString());
        Assert.Equal("temporarily_unavailable", json.GetProperty("error").GetString());
        Assert.Equal(HttpStatusCode.Created, other.StatusCode);
    }

    [Fact]
    public async Task The_prefix_is_stored_as_a_32_for_ipv4_and_a_64_for_ipv6()
    {
        Factory.WithMcp();

        await AgentFlows.RegisterAsync(Client, address: "203.0.113.7");
        await AgentFlows.RegisterAsync(Client, address: "2001:db8:1:2::77");

        var stored = await InDbAsync(db => db.AgentClients.Select(c => c.RegisteredFrom).ToListAsync());
        Assert.Equal(["2001:db8:1:2::/64", "203.0.113.7/32"], stored.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Twenty_five_registrations_at_once_from_one_address_make_exactly_twenty_clients()
    {
        Factory.WithMcp();

        // Warm the connection pool first: 25 queries hold 25 connections at the same moment, so the burst below finds them open. A cold pool
        // makes the burst open 25 physical connections at once, and under load one can pass the 30 s connect timeout and answer 500, which
        // says nothing about the cap. The queries write nothing and register no client.
        await Task.WhenAll(Enumerable.Range(0, 25).Select(_ =>
            InDbAsync(db => db.Database.ExecuteSqlRawAsync("SELECT pg_sleep(0.5)", TestContext.Current.CancellationToken))));

        var answers = await Task.WhenAll(Enumerable.Range(0, 25).Select(async _ =>
            (await AgentFlows.RegisterAsync(Client, address: "203.0.113.7")).Response.StatusCode));

        var statuses = string.Join(", ", answers.GroupBy(a => a).OrderBy(g => g.Key).Select(g => $"{(int)g.Key} x {g.Count()}"));
        Assert.True(answers.All(a => a is HttpStatusCode.Created or HttpStatusCode.ServiceUnavailable), $"Only 201 and 503 are expected, got: {statuses}");
        Assert.Equal(20, answers.Count(a => a == HttpStatusCode.Created));
        Assert.Equal(5, answers.Count(a => a == HttpStatusCode.ServiceUnavailable));
        Assert.Equal(20, await InDbAsync(db => db.AgentClients.CountAsync()));
    }

    [Fact]
    public async Task Two_addresses_of_one_ipv6_64_share_a_cap()
    {
        Factory.WithMcp();

        for (var i = 0; i < 20; i++)
        {
            await AgentFlows.RegisterAsync(Client, address: $"2001:db8:1:2::{i + 1:x}");
        }

        var (refused, _) = await AgentFlows.RegisterAsync(Client, address: "2001:db8:1:2:ffff::1");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, refused.StatusCode);
    }

    [Fact]
    public async Task With_1000_unredeemed_clients_a_new_address_is_503()
    {
        Factory.WithMcp();
        await InDbAsync(db => db.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO "OpenIddictApplications" ("Id", "ClientId", "ClientType", "ConsentType", "ConcurrencyToken")
            SELECT 'cap-' || g, 'cap' || lpad(g::text, 21, '0'), 'public', 'explicit', 'x' FROM generate_series(1, 1000) g;
            INSERT INTO "AgentClients" ("ApplicationId", "ClientId", "Method", "Name", "RegisteredFrom", "RegisteredAt")
            SELECT 'cap-' || g, 'cap' || lpad(g::text, 21, '0'), 'dynamic', 'Cap', '10.' || (g / 250) || '.' || (g % 250) || '.0/32', now()
            FROM generate_series(1, 1000) g;
            """));

        var (refused, _) = await AgentFlows.RegisterAsync(Client, address: "198.51.100.9");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, refused.StatusCode);
    }

    [Fact]
    public async Task Operator_clients_never_count()
    {
        Factory.WithMcp();
        await InDbAsync(db => db.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO "OpenIddictApplications" ("Id", "ClientId", "ClientType", "ConsentType", "ConcurrencyToken")
            SELECT 'op-' || g, 'op' || lpad(g::text, 22, '0'), 'public', 'explicit', 'x' FROM generate_series(1, 1000) g;
            INSERT INTO "AgentClients" ("ApplicationId", "ClientId", "Method", "Name", "RegisteredAt")
            SELECT 'op-' || g, 'op' || lpad(g::text, 22, '0'), 'operator', 'Op', now() FROM generate_series(1, 1000) g;
            """));

        var (created, _) = await AgentFlows.RegisterAsync(Client, address: "198.51.100.9");

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
    }
}
