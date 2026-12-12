using System.Net;
using System.Text;
using Auth.Infrastructure.Persistence;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Agents;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OpenIddict.Abstractions;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023, criterion 8: metadata-document clients through a fake handler. No test reaches the network.</summary>
public sealed class ClientMetadataDocumentTests(PostgresFixture postgres, KeyMaterialFixture keys) : AgentTestBase(postgres, keys)
{
    private static readonly string Doc = FakeMetadataServer.Url();

    [Fact]
    public async Task A_matching_document_creates_the_client()
    {
        Metadata.Serve(Doc);

        Assert.Null(await ResolveAsync(Doc));

        var row = await ClientRowAsync(Doc);
        Assert.NotNull(row);
        Assert.Equal(AgentClient.MetadataDocument, row.Method);
        Assert.Equal("Test agent", row.Name);
        Assert.Equal("203.0.113.7/32", row.RegisteredFrom);
        Assert.Equal(Clock.GetUtcNow().AddHours(1), row.MetadataExpiresAt!.Value, TimeSpan.FromSeconds(1));
        await using var scope = Factory.Services.CreateAsyncScope();
        var applications = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
        var application = await applications.FindByClientIdAsync(Doc, TestContext.Current.CancellationToken);
        Assert.NotNull(application);
        Assert.Equal([AgentFlows.LoopbackRedirect], await applications.GetRedirectUrisAsync(application, TestContext.Current.CancellationToken));
    }

    public static TheoryData<string> BadAnswers =>
    [
        "client_id_one_character_off", "redirect", "redirect_with_valid_body", "body_over_5_kib", "text_media_type", "server_error", "gzip", "json_array",
        "bidi_name", "invisible_name", "javascript_redirect", "secret_auth_method", "password_grant", "http_client_uri", "trailing_dot_client_uri", "six_redirects",
    ];

    [Theory]
    [MemberData(nameof(BadAnswers))]
    public async Task Each_bad_answer_is_invalid_client_and_creates_nothing(string answer)
    {
        Metadata.Answer(Doc, () => BadAnswer(answer));

        Assert.Equal(AgentErrors.InvalidClient, await ResolveAsync(Doc));

        Assert.Null(await ClientRowAsync(Doc));
        Assert.Equal(0, await InDbAsync(db => db.Set<OpenIddict.EntityFrameworkCore.Models.OpenIddictEntityFrameworkCoreApplication>()
            .CountAsync(a => a.ClientId == Doc, TestContext.Current.CancellationToken)));
    }

    private static HttpResponseMessage BadAnswer(string answer)
    {
        var document = FakeMetadataServer.DocumentOf(Doc);
        switch (answer)
        {
            case "client_id_one_character_off":
                document["client_id"] = Doc[..^1] + "x";
                break;
            case "redirect":
                var moved = new HttpResponseMessage(HttpStatusCode.Found);
                moved.Headers.Location = new Uri(FakeMetadataServer.Url("other.json"));
                return moved;
            case "redirect_with_valid_body":
                // A 302 whose body is a good document: only the status check refuses it, and nothing may follow Location.
                var movedWithBody = FakeMetadataServer.Json(System.Text.Json.JsonSerializer.Serialize(document));
                movedWithBody.StatusCode = HttpStatusCode.Found;
                movedWithBody.Headers.Location = new Uri(FakeMetadataServer.Url("other.json"));
                return movedWithBody;
            case "body_over_5_kib":
                document["padding"] = new string('a', 5 * 1024);
                break;
            case "text_media_type":
                return FakeMetadataServer.Json(System.Text.Json.JsonSerializer.Serialize(document), "text/plain");
            case "server_error":
                return new HttpResponseMessage(HttpStatusCode.InternalServerError);
            case "gzip":
                var zipped = FakeMetadataServer.Json(System.Text.Json.JsonSerializer.Serialize(document));
                zipped.Content.Headers.ContentEncoding.Add("gzip");
                return zipped;
            case "json_array":
                return FakeMetadataServer.Json("[]");
            case "bidi_name":
                document["client_name"] = "Agent" + (char)0x202E;
                break;
            case "invisible_name":
                document["client_name"] = char.ConvertFromUtf32(0x200B) + char.ConvertFromUtf32(0x3164);
                break;
            case "javascript_redirect":
                document["redirect_uris"] = new[] { "javascript:alert(1)" };
                break;
            case "secret_auth_method":
                document["token_endpoint_auth_method"] = "client_secret_basic";
                break;
            case "password_grant":
                document["grant_types"] = new[] { "authorization_code", "password" };
                break;
            case "trailing_dot_client_uri":
                document["client_uri"] = "https://agent.example./";
                break;
            case "http_client_uri":
                document["client_uri"] = "http://agent.example";
                break;
            case "six_redirects":
                document["redirect_uris"] = Enumerable.Range(1, 6).Select(i => $"http://127.0.0.1/cb{i}").ToArray();
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(answer), answer, null);
        }

        return FakeMetadataServer.Json(System.Text.Json.JsonSerializer.Serialize(document));
    }

    [Fact]
    public async Task A_fetch_that_takes_longer_than_five_seconds_is_invalid_client()
    {
        Metadata.Hold(Doc, Task.Delay(Timeout.Infinite, TestContext.Current.CancellationToken), () => FakeMetadataServer.Json("{}"));

        var resolving = ResolveAsync(Doc);
        await Metadata.WaitForEnteredAsync(1);
        Clock.Advance(TimeSpan.FromSeconds(6));

        Assert.Equal(AgentErrors.InvalidClient, await resolving.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        Assert.Null(await ClientRowAsync(Doc));
    }

    [Fact]
    public async Task A_body_cut_off_partway_is_invalid_client_and_remembered()
    {
        Metadata.Answer(Doc, () => ScriptedBodyContent.Response((n, buffer, _) =>
        {
            if (n > 0)
            {
                throw new HttpIOException(HttpRequestError.ResponseEnded);
            }

            var half = Encoding.UTF8.GetBytes("{\"client_id\":");
            half.CopyTo(buffer);
            return ValueTask.FromResult(half.Length);
        }));

        Assert.Equal(AgentErrors.InvalidClient, await ResolveAsync(Doc));
        Assert.Equal(AgentErrors.InvalidClient, await ResolveAsync(Doc));

        Assert.Equal(1, Metadata.Calls);
        Assert.Null(await ClientRowAsync(Doc));
    }

    [Fact]
    public async Task A_body_that_drips_past_five_seconds_is_invalid_client()
    {
        Metadata.Answer(Doc, () => ScriptedBodyContent.Response(async (n, buffer, cancellationToken) =>
        {
            if (n == 0)
            {
                buffer.Span[0] = (byte)'{';
                return 1;
            }

            await Task.Delay(Timeout.Infinite, cancellationToken);
            return 0;
        }));

        var resolving = ResolveAsync(Doc);
        await Metadata.WaitForEnteredAsync(1);
        Clock.Advance(TimeSpan.FromSeconds(6));

        Assert.Equal(AgentErrors.InvalidClient, await resolving.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        Assert.Null(await ClientRowAsync(Doc));
    }

    [Fact]
    public async Task The_failure_memory_is_capped_and_swept()
    {
        var fetcher = Factory.Services.GetRequiredService<ClientMetadataFetcher>();
        for (var i = 0; i < ClientMetadataFetcher.MaxRemembered; i++)
        {
            Assert.Null(await fetcher.FetchAsync(FakeMetadataServer.Url($"missing{i}.json"), TestContext.Current.CancellationToken));
        }

        Assert.Equal(ClientMetadataFetcher.MaxRemembered, fetcher.RememberedFailures);
        var calls = Metadata.Calls;
        Metadata.Serve(Doc);

        // Full of live entries: the next URL is refused without a fetch, and nothing is added.
        Assert.Null(await fetcher.FetchAsync(Doc, TestContext.Current.CancellationToken));
        Assert.Equal(calls, Metadata.Calls);
        Assert.Equal(ClientMetadataFetcher.MaxRemembered, fetcher.RememberedFailures);

        // After five minutes every entry has expired: the sweep makes room and the fetch goes through.
        Clock.Advance(TimeSpan.FromMinutes(5) + TimeSpan.FromSeconds(1));
        Assert.NotNull(await fetcher.FetchAsync(Doc, TestContext.Current.CancellationToken));
        Assert.Equal(calls + 1, Metadata.Calls);
        Assert.True(fetcher.RememberedFailures < 10);
    }

    [Fact]
    public async Task A_failed_url_is_not_fetched_again_within_five_minutes()
    {
        Metadata.Answer(Doc, () => new HttpResponseMessage(HttpStatusCode.InternalServerError));

        Assert.Equal(AgentErrors.InvalidClient, await ResolveAsync(Doc));
        Metadata.Serve(Doc);
        Clock.Advance(TimeSpan.FromMinutes(5) - TimeSpan.FromSeconds(1));
        Assert.Equal(AgentErrors.InvalidClient, await ResolveAsync(Doc));
        Assert.Equal(1, Metadata.Calls);

        Clock.Advance(TimeSpan.FromSeconds(2));
        Assert.Null(await ResolveAsync(Doc));
        Assert.Equal(2, Metadata.Calls);
    }

    public static TheoryData<string?, int> Lifetimes => new()
    {
        { null, 60 },
        { "max-age=60", 5 },
        { "max-age=7200", 120 },
        { "public, max-age=172800", 24 * 60 },
    };

    [Theory]
    [MemberData(nameof(Lifetimes))]
    public async Task The_cache_follows_max_age_within_its_bounds(string? cacheControl, int minutes)
    {
        Metadata.Serve(Doc, cacheControl: cacheControl);

        Assert.Null(await ResolveAsync(Doc));

        var row = await ClientRowAsync(Doc);
        Assert.Equal(Clock.GetUtcNow().AddMinutes(minutes), row!.MetadataExpiresAt!.Value, TimeSpan.FromSeconds(1));
        Assert.Null(await ResolveAsync(Doc));
        Assert.Equal(1, Metadata.Calls);
    }

    [Fact]
    public async Task An_expired_copy_whose_fetch_fails_is_refused_not_used()
    {
        Metadata.Serve(Doc);
        Assert.Null(await ResolveAsync(Doc));
        Metadata.Answer(Doc, () => new HttpResponseMessage(HttpStatusCode.InternalServerError));

        Clock.Advance(TimeSpan.FromHours(1) + TimeSpan.FromSeconds(1));

        Assert.Equal(AgentErrors.InvalidClient, await ResolveAsync(Doc));
        Assert.Equal(2, Metadata.Calls);
    }

    [Fact]
    public async Task An_expired_copy_is_fetched_again_and_its_redirects_replaced()
    {
        Metadata.Serve(Doc);
        Assert.Null(await ResolveAsync(Doc));
        Metadata.Serve(Doc, FakeMetadataServer.DocumentOf(Doc, "Renamed agent", ["http://127.0.0.1/other"]));

        Clock.Advance(TimeSpan.FromHours(1) + TimeSpan.FromSeconds(1));

        Assert.Null(await ResolveAsync(Doc));
        var row = await ClientRowAsync(Doc);
        Assert.Equal("Renamed agent", row!.Name);
        await using var scope = Factory.Services.CreateAsyncScope();
        var applications = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
        var application = await applications.FindByClientIdAsync(Doc, TestContext.Current.CancellationToken);
        Assert.Equal(["http://127.0.0.1/other"], await applications.GetRedirectUrisAsync(application!, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Two_parallel_requests_for_one_url_cause_one_fetch_and_one_client()
    {
        var gate = new TaskCompletionSource();
        Metadata.Hold(Doc, gate.Task, () => FakeMetadataServer.Json(System.Text.Json.JsonSerializer.Serialize(FakeMetadataServer.DocumentOf(Doc))));

        var flights = Factory.Services.GetRequiredService<ClientMetadataFlights>();
        var first = ResolveAsync(Doc);
        var second = ResolveAsync(Doc);

        // Both callers joined before anything could finish: the second one did not start a resolve of its own.
        Assert.Equal(1, flights.Joined);
        Assert.Equal(1, flights.InFlight);
        await Metadata.WaitForEnteredAsync(1);
        gate.SetResult();

        Assert.Null(await first);
        Assert.Null(await second);
        Assert.Equal(1, Metadata.Calls);
        Assert.Equal(1, await InDbAsync(db => db.AgentClients.CountAsync(c => c.ClientId == Doc, TestContext.Current.CancellationToken)));
    }

    [Fact]
    public async Task A_ninth_parallel_fetch_waits_for_a_free_slot()
    {
        var gate = new TaskCompletionSource();
        var urls = Enumerable.Range(1, 9).Select(i => FakeMetadataServer.Url($"c{i}.json")).ToArray();
        foreach (var url in urls)
        {
            Metadata.Hold(url, gate.Task, () => new HttpResponseMessage(HttpStatusCode.InternalServerError));
        }

        var fetcher = Factory.Services.GetRequiredService<ClientMetadataFetcher>();
        var fetches = urls.Select(u => fetcher.FetchAsync(u, TestContext.Current.CancellationToken)).ToArray();
        await Metadata.WaitForEnteredAsync(8);
        await Task.Delay(300, TestContext.Current.CancellationToken);

        Assert.Equal(8, Metadata.Entered);
        gate.SetResult();
        await Task.WhenAll(fetches);
        Assert.Equal(9, Metadata.Entered);
    }

    [Fact]
    public async Task A_fetch_that_finds_no_slot_within_five_seconds_is_refused_and_not_remembered()
    {
        var gate = new TaskCompletionSource();
        var held = Enumerable.Range(1, ClientMetadataFetcher.MaxConcurrent).Select(i => FakeMetadataServer.Url($"held{i}.json")).ToArray();
        foreach (var url in held)
        {
            Metadata.HoldIgnoringCancellation(url, gate.Task, () => new HttpResponseMessage(HttpStatusCode.InternalServerError));
        }

        var late = FakeMetadataServer.Url("late.json");
        Metadata.Serve(late);
        var fetcher = Factory.Services.GetRequiredService<ClientMetadataFetcher>();
        var holding = held.Select(u => fetcher.FetchAsync(u, TestContext.Current.CancellationToken)).ToArray();
        try
        {
            await Metadata.WaitForEnteredAsync(ClientMetadataFetcher.MaxConcurrent);

            // The 9th finds all 8 slots taken: it is refused when its own 5 seconds are over, not queued without a limit.
            var ninth = fetcher.FetchAsync(late, TestContext.Current.CancellationToken);
            await Task.Delay(200, TestContext.Current.CancellationToken);
            Assert.False(ninth.IsCompleted);
            Clock.Advance(TimeSpan.FromSeconds(6));

            Assert.Null(await ninth.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
            Assert.Equal(ClientMetadataFetcher.MaxConcurrent, Metadata.Entered);
            Assert.Equal(ClientMetadataFetcher.MaxConcurrent, Metadata.Calls);

            // Not a failed URL: once the slots are free, the same URL is fetched.
            gate.SetResult();
            await Task.WhenAll(holding);
            Assert.NotNull(await fetcher.FetchAsync(late, TestContext.Current.CancellationToken));
            Assert.Equal(ClientMetadataFetcher.MaxConcurrent + 1, Metadata.Calls);
        }
        finally
        {
            gate.TrySetResult();   // a failed assert must not leave the 8 held requests waiting for ever
        }
    }

    [Fact]
    public async Task The_wait_for_a_slot_and_the_network_share_one_five_second_budget()
    {
        var gates = Enumerable.Range(1, ClientMetadataFetcher.MaxConcurrent).Select(_ => new TaskCompletionSource()).ToArray();
        for (var i = 0; i < gates.Length; i++)
        {
            Metadata.HoldIgnoringCancellation(FakeMetadataServer.Url($"held{i}.json"), gates[i].Task, () => new HttpResponseMessage(HttpStatusCode.InternalServerError));
        }

        // The 9th, once it has a slot, hangs on the network until it is cancelled.
        var ninthUrl = FakeMetadataServer.Url("ninth.json");
        Metadata.Hold(ninthUrl, Task.Delay(Timeout.Infinite, TestContext.Current.CancellationToken), () => FakeMetadataServer.Json("{}"));
        var fetcher = Factory.Services.GetRequiredService<ClientMetadataFetcher>();
        var holding = Enumerable.Range(0, gates.Length).Select(i => fetcher.FetchAsync(FakeMetadataServer.Url($"held{i}.json"), TestContext.Current.CancellationToken)).ToArray();
        try
        {
            await Metadata.WaitForEnteredAsync(ClientMetadataFetcher.MaxConcurrent);
            var ninth = fetcher.FetchAsync(ninthUrl, TestContext.Current.CancellationToken);

            // 3 seconds in the queue, then a slot frees and the 9th reaches the network.
            Clock.Advance(TimeSpan.FromSeconds(3));
            gates[0].SetResult();
            await Metadata.WaitForEnteredAsync(ClientMetadataFetcher.MaxConcurrent + 1);

            // 3 more seconds: 6 from its start. With a fresh 5 seconds for the network it would still be running.
            // The wait is under 5 real seconds: the HTTP client's own real-time timeout of 5 seconds must not be what ends it.
            Clock.Advance(TimeSpan.FromSeconds(3));
            Assert.Null(await ninth.WaitAsync(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken));
        }
        finally
        {
            foreach (var gate in gates)
            {
                gate.TrySetResult();
            }
        }

        await Task.WhenAll(holding);
    }

    [Fact]
    public async Task A_waiter_that_leaves_does_not_cancel_the_fetch_the_other_waiter_needs()
    {
        var gate = new TaskCompletionSource();
        Metadata.Hold(Doc, gate.Task, () => FakeMetadataServer.Json(System.Text.Json.JsonSerializer.Serialize(FakeMetadataServer.DocumentOf(Doc))));
        var fetcher = Factory.Services.GetRequiredService<ClientMetadataFetcher>();
        using var leaving = new CancellationTokenSource();

        var first = fetcher.FetchAsync(Doc, leaving.Token);
        var second = fetcher.FetchAsync(Doc, TestContext.Current.CancellationToken);
        await Metadata.WaitForEnteredAsync(1);
        await leaving.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        gate.SetResult();

        Assert.NotNull(await second);
        Assert.Equal(1, Metadata.Calls);
    }

    [Fact]
    public async Task A_full_failure_memory_is_a_hard_cap_for_fetches_that_run_at_once()
    {
        var fetcher = Factory.Services.GetRequiredService<ClientMetadataFetcher>();
        for (var i = 0; i < ClientMetadataFetcher.MaxRemembered - 2; i++)
        {
            Assert.Null(await fetcher.FetchAsync(FakeMetadataServer.Url($"missing{i}.json"), TestContext.Current.CancellationToken));
        }

        var gate = new TaskCompletionSource();
        var urls = Enumerable.Range(1, 6).Select(i => FakeMetadataServer.Url($"burst{i}.json")).ToArray();
        foreach (var url in urls)
        {
            Metadata.Hold(url, gate.Task, () => new HttpResponseMessage(HttpStatusCode.InternalServerError));
        }

        var fetches = urls.Select(u => fetcher.FetchAsync(u, TestContext.Current.CancellationToken)).ToArray();

        // Two places are left: two fetches run, the other four are refused at once and never fetch.
        Assert.Equal(4, fetches.Count(f => f.IsCompleted));
        await Metadata.WaitForEnteredAsync(2);
        gate.SetResult();
        await Task.WhenAll(fetches);
        Assert.Equal(2, Metadata.Entered);
        Assert.Equal(ClientMetadataFetcher.MaxRemembered, fetcher.RememberedFailures);
    }

    [Fact]
    public async Task A_full_failure_memory_is_swept_at_most_once_a_second()
    {
        var fetcher = Factory.Services.GetRequiredService<ClientMetadataFetcher>();
        for (var i = 0; i < ClientMetadataFetcher.MaxRemembered; i++)
        {
            Assert.Null(await fetcher.FetchAsync(FakeMetadataServer.Url($"missing{i}.json"), TestContext.Current.CancellationToken));
        }

        var before = fetcher.Sweeps;
        for (var i = 0; i < 50; i++)
        {
            Assert.Null(await fetcher.FetchAsync(FakeMetadataServer.Url($"refused{i}.json"), TestContext.Current.CancellationToken));
        }

        Assert.Equal(before + 1, fetcher.Sweeps);

        Clock.Advance(TimeSpan.FromSeconds(2));
        Assert.Null(await fetcher.FetchAsync(Doc, TestContext.Current.CancellationToken));
        Assert.Equal(before + 2, fetcher.Sweeps);
    }

    [Fact]
    public async Task A_resolve_that_throws_is_not_kept_and_the_next_one_runs()
    {
        Metadata.Answer(Doc, () => throw new InvalidOperationException("scripted fault"));
        var flights = Factory.Services.GetRequiredService<ClientMetadataFlights>();

        await Assert.ThrowsAsync<InvalidOperationException>(() => ResolveAsync(Doc));
        Assert.Equal(0, flights.InFlight);

        Metadata.Serve(Doc);
        Assert.Null(await ResolveAsync(Doc));
        Assert.Equal(2, Metadata.Calls);
        Assert.NotNull(await ClientRowAsync(Doc));
    }

    [Fact]
    public async Task A_caller_that_leaves_a_shared_resolve_does_not_stop_the_other_caller()
    {
        var gate = new TaskCompletionSource();
        Metadata.Hold(Doc, gate.Task, () => FakeMetadataServer.Json(System.Text.Json.JsonSerializer.Serialize(FakeMetadataServer.DocumentOf(Doc))));
        var flights = Factory.Services.GetRequiredService<ClientMetadataFlights>();
        using var leaving = new CancellationTokenSource();

        var first = flights.RunAsync(Doc, "203.0.113.7/32", leaving.Token);
        var second = flights.RunAsync(Doc, "203.0.113.7/32", TestContext.Current.CancellationToken);
        await Metadata.WaitForEnteredAsync(1);
        await leaving.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        gate.SetResult();

        Assert.Null(await second);
        Assert.Equal(1, Metadata.Calls);
        Assert.NotNull(await ClientRowAsync(Doc));
    }

    // Review of minor batch A, Minor 1: Task.WaitAsync drops its continuation when its waiter leaves, so a later fault of the shared resolve
    // that nothing catches would be unobserved and unlogged. The flights log it once, by type, without the URL.
    [Fact]
    public async Task A_fault_of_a_shared_resolve_after_its_only_caller_left_is_logged_without_the_url()
    {
        var logs = new CapturingLoggerProvider();
        Factory.WithServices(services => services.AddSingleton<Microsoft.Extensions.Logging.ILoggerProvider>(logs));
        var gate = new TaskCompletionSource();
        Metadata.Hold(Doc, gate.Task, () => throw new InvalidOperationException("scripted-fault-marker"));
        var flights = Factory.Services.GetRequiredService<ClientMetadataFlights>();
        using var leaving = new CancellationTokenSource();

        var only = flights.RunAsync(Doc, "203.0.113.7/32", leaving.Token);
        await Metadata.WaitForEnteredAsync(1);
        await leaving.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => only);
        gate.SetResult();

        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!logs.Entries.Any(e => e.Category.EndsWith(nameof(ClientMetadataFlights), StringComparison.Ordinal)) && DateTime.UtcNow < deadline)
        {
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }

        var entry = Assert.Single(logs.Entries, e => e.Category.EndsWith(nameof(ClientMetadataFlights), StringComparison.Ordinal));
        Assert.Equal(Microsoft.Extensions.Logging.LogLevel.Error, entry.Level);
        Assert.Contains(nameof(InvalidOperationException), entry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("agent.example", logs.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_metadata_client_logs_no_url()
    {
        var logs = new CapturingLoggerProvider();
        Factory.WithServices(services => services.AddSingleton<Microsoft.Extensions.Logging.ILoggerProvider>(logs));
        Metadata.Serve(Doc);

        Assert.Null(await ResolveAsync(Doc));

        Assert.DoesNotContain("agent.example", logs.Text, StringComparison.Ordinal);
    }

    public static TheoryData<string> BadUrls =>
    [
        "https://agent.example/client.json?x=1",
        "https://agent.example./client.json",
        "https://agent.example/./client.json",
        "https://agent.example/a/../client.json",
        "https://agent.example/a/%2e%2e/client.json",
        "https://agent.example/a/%2E/client.json",
        "https://agent.example:8443/client.json",
        "https://user@agent.example/client.json",
        "https://203.0.113.10/client.json",
        "https://[2606:4700::1111]/client.json",
        "https://agent.example",
        "https://agent.example/",
        "https://agent.example/client.json#x",
        "http://agent.example/client.json",
        "https://agenté.example/client.json",
        "https://agent.example/client json",
    ];

    [Theory]
    [MemberData(nameof(BadUrls))]
    public async Task Url_rules_refuse_each_bad_form(string url)
    {
        Assert.False(ClientMetadataUrl.IsValid(url));
        Assert.Equal(AgentErrors.InvalidClient, await ResolveAsync(url));
        Assert.Equal(0, Metadata.Calls);
    }

    [Fact]
    public async Task A_url_of_513_characters_is_refused_without_a_fetch()
    {
        var url = FakeMetadataServer.UrlOfLength(513);
        Metadata.Serve(url);

        Assert.Equal(AgentErrors.InvalidClient, await ResolveAsync(url));
        Assert.Equal(0, Metadata.Calls);
    }

    [Theory]
    [InlineData(100)]
    [InlineData(101)]
    [InlineData(512)]
    public async Task Client_ids_of_100_101_and_512_characters_are_stored(int length)
    {
        var url = FakeMetadataServer.UrlOfLength(length);
        Metadata.Serve(url);

        Assert.Null(await ResolveAsync(url));

        await using var scope = Factory.Services.CreateAsyncScope();
        var applications = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
        Assert.NotNull(await applications.FindByClientIdAsync(url, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Port_443_written_out_is_accepted()
    {
        Assert.True(ClientMetadataUrl.IsValid("https://agent.example:443/client.json"));
        Assert.False(ClientMetadataUrl.IsMetadataUrl("k3f9x0q2m7c8v1b6n4z5w8e2"));
    }

    [Fact]
    public async Task A_blocked_host_is_refused_without_a_fetch()
    {
        Metadata.Serve(Doc);
        await InDbAsync(async db =>
        {
            db.AgentClientHostBlocks.Add(new AgentClientHostBlock { Host = "agent.example", BlockedAt = Clock.GetUtcNow() });
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
            return 0;
        });

        Assert.Equal(AgentErrors.InvalidClient, await ResolveAsync(Doc));
        Assert.Equal(0, Metadata.Calls);
    }

    [Fact]
    public async Task A_block_of_a_parent_host_refuses_a_document_on_a_subdomain_without_a_fetch()
    {
        var url = "https://a.example.com/client.json";
        Metadata.Serve(url);
        await InDbAsync(async db =>
        {
            db.AgentClientHostBlocks.Add(new AgentClientHostBlock { Host = "example.com", BlockedAt = Clock.GetUtcNow() });
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
            return 0;
        });

        Assert.Equal(AgentErrors.InvalidClient, await ResolveAsync(url));
        Assert.Equal(0, Metadata.Calls);
    }

    [Fact]
    public async Task A_document_with_a_redirect_on_a_blocked_host_is_refused()
    {
        Metadata.Serve(Doc, FakeMetadataServer.DocumentOf(Doc, redirects: ["https://blocked.example/cb"]));
        await InDbAsync(async db =>
        {
            db.AgentClientHostBlocks.Add(new AgentClientHostBlock { Host = "blocked.example", BlockedAt = Clock.GetUtcNow() });
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
            return 0;
        });

        Assert.Equal(AgentErrors.InvalidClient, await ResolveAsync(Doc));
        Assert.Null(await ClientRowAsync(Doc));
    }

    [Fact]
    public async Task A_full_prefix_refuses_a_new_document_client_without_a_fetch()
    {
        await SeedClientsAsync("203.0.113.7/32", AgentClientStore.PerPrefixCap);
        Metadata.Serve(Doc);

        Assert.Equal(AgentErrors.TemporarilyUnavailable, await ResolveAsync(Doc, "203.0.113.7/32"));
        Assert.Equal(0, Metadata.Calls);
        Assert.Null(await ResolveAsync(Doc, "198.51.100.9/32"));
    }
}
