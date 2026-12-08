using Auth.Server.Admin;

namespace Auth.IntegrationTests;

public sealed class AdminArgumentsTests
{
    private static AdminCommand Command(params string[] args)
    {
        var result = AdminArguments.Parse(args);

        Assert.Null(result.Error);
        return Assert.IsAssignableFrom<AdminCommand>(result.Command);
    }

    private static string Error(params string[] args)
    {
        var result = AdminArguments.Parse(args);

        Assert.Null(result.Command);
        return Assert.IsType<string>(result.Error);
    }

    [Fact]
    public void Create_org_takes_a_name()   // criterion 1
    {
        Assert.Equal(new CreateOrgCommand("Acme"), Command("create-org", "--name", "Acme"));
        Assert.Equal(new CreateOrgCommand("Acme sp. z o.o."), Command("create-org", "--name=Acme sp. z o.o."));
    }

    [Fact]
    public void Invite_takes_an_org_an_email_and_a_role_in_any_order()
    {
        var expected = new InviteCommand("11111111-1111-1111-1111-111111111111", "boss@acme.test", "admin");

        Assert.Equal(expected, Command("invite", "--org", "11111111-1111-1111-1111-111111111111", "--email", "boss@acme.test", "--role", "admin"));
        Assert.Equal(expected, Command("invite", "--role=admin", "--email=boss@acme.test", "--org=11111111-1111-1111-1111-111111111111"));
    }

    [Fact]
    public void List_orgs_takes_nothing()
    {
        Assert.Equal(new ListOrgsCommand(), Command("list-orgs"));
    }

    [Fact]
    public void Remove_member_takes_an_org_an_email_and_optionally_force()   // criterion 22
    {
        Assert.Equal(
            new RemoveMemberCommand("11111111-1111-1111-1111-111111111111", "a@acme.test", false),
            Command("remove-member", "--org", "11111111-1111-1111-1111-111111111111", "--email", "a@acme.test"));
        Assert.Equal(
            new RemoveMemberCommand("11111111-1111-1111-1111-111111111111", "a@acme.test", true),
            Command("remove-member", "--force", "--org", "11111111-1111-1111-1111-111111111111", "--email=a@acme.test"));
    }

    [Fact]
    public void A_value_may_hold_an_equals_sign_and_be_empty()
    {
        Assert.Equal(new CreateOrgCommand("a=b"), Command("create-org", "--name=a=b"));
        Assert.Equal(new CreateOrgCommand(""), Command("create-org", "--name="));   // refused later, as a name
    }

    [Fact]
    public void No_command_and_an_unknown_command_are_errors()
    {
        Assert.Equal("missing_command", Error());
        Assert.Equal("unknown_command", Error("drop-org"));
        Assert.Equal("unknown_command", Error("--name", "Acme"));
        Assert.Equal("unknown_command", Error("Create-Org", "--name", "Acme"));
    }

    [Fact]
    public void An_option_the_command_does_not_have_is_an_error()
    {
        Assert.Equal("unknown_option", Error("create-org", "--name", "Acme", "--force"));
        Assert.Equal("unknown_option", Error("invite", "--org", "x", "--email", "y", "--role", "z", "--force"));
        Assert.Equal("unknown_option", Error("list-orgs", "--all"));
        Assert.Equal("unknown_option", Error("remove-member", "--org", "x", "--email", "y", "--role", "z"));
    }

    [Fact]
    public void A_missing_option_is_an_error()
    {
        Assert.Equal("missing_option", Error("create-org"));
        Assert.Equal("missing_option", Error("invite", "--org", "x", "--email", "y"));
        Assert.Equal("missing_option", Error("remove-member", "--force", "--org", "x"));
    }

    [Fact]
    public void An_option_without_a_value_is_an_error()
    {
        Assert.Equal("missing_value", Error("create-org", "--name"));
        Assert.Equal("missing_value", Error("invite", "--org", "--email", "y", "--role", "z"));   // the next word is an option, not a value
    }

    [Fact]
    public void A_repeated_option_is_an_error()
    {
        Assert.Equal("duplicate_option", Error("create-org", "--name", "A", "--name", "B"));
        Assert.Equal("duplicate_option", Error("remove-member", "--org", "x", "--email", "y", "--force", "--force"));
    }

    [Fact]
    public void A_flag_takes_no_value_and_a_word_without_dashes_is_not_expected()
    {
        Assert.Equal("unknown_option", Error("remove-member", "--org", "x", "--email", "y", "--force=yes"));
        Assert.Equal("unexpected_argument", Error("create-org", "Acme"));
        Assert.Equal("unexpected_argument", Error("list-orgs", "now"));
        Assert.Equal("unexpected_argument", Error("create-org", "--name", "A", "B"));
    }

    [Fact]
    public void The_three_key_commands_are_read()   // spec 0020 → Operator CLI
    {
        Assert.Equal(
            new CreateKeyCommand("0b0c", "nightly import", "a:b,c:d", "30"),
            Command("create-key", "--org", "0b0c", "--label", "nightly import", "--permissions", "a:b,c:d", "--days", "30"));
        Assert.Equal(new RevokeKeyCommand("k1"), Command("revoke-key", "--key", "k1"));
        Assert.Equal(new ListKeysCommand("0b0c"), Command("list-keys", "--org", "0b0c"));
    }

    [Theory]
    [InlineData("create-key", "--org", "x", "--label", "y", "--permissions", "z")]
    [InlineData("revoke-key")]
    [InlineData("list-keys")]
    public void A_key_command_needs_every_option(params string[] args)
    {
        Assert.Equal("missing_option", Error(args));
    }

    [Fact]
    public void The_usage_lists_the_three_key_commands()
    {
        Assert.Contains("create-key", AdminArguments.Usage, StringComparison.Ordinal);
        Assert.Contains("revoke-key    --key <id>", AdminArguments.Usage, StringComparison.Ordinal);
        Assert.Contains("list-keys     --org <id>", AdminArguments.Usage, StringComparison.Ordinal);
    }

    [Fact]
    public void The_usage_names_twelve_commands()
    {
        var commands = AdminArguments.Usage.ReplaceLineEndings("\n").Split('\n').Skip(1).Count(l => l.StartsWith("  ", StringComparison.Ordinal));

        Assert.Equal(12, commands);
    }

    [Fact]
    public void Add_client_takes_a_repeated_redirect_uri()
    {
        var parsed = AdminArguments.Parse(["add-client", "--name", "Agent", "--redirect-uri", "https://a.example/cb", "--redirect-uri", "http://127.0.0.1/cb"]);

        var command = Assert.IsType<AddClientCommand>(parsed.Command);
        Assert.Equal(["https://a.example/cb", "http://127.0.0.1/cb"], command.RedirectUris);
    }

    [Theory]
    [InlineData(new[] { "block-client" }, "missing_option")]
    [InlineData(new[] { "block-client", "--client", "a", "--host", "b" }, "unexpected_argument")]
    [InlineData(new[] { "unblock-client" }, "missing_option")]
    [InlineData(new[] { "add-client", "--name", "x" }, "missing_option")]
    [InlineData(new[] { "list-clients", "--blocked", "--blocked" }, "duplicate_option")]
    public void Client_commands_refuse_broken_arguments(string[] args, string error)
    {
        Assert.Equal(error, AdminArguments.Parse(args).Error);
    }

    [Fact]
    public void Block_client_takes_one_of_client_or_host()
    {
        Assert.Equal(new BlockClientCommand("id-1", null), AdminArguments.Parse(["block-client", "--client", "id-1"]).Command);
        Assert.Equal(new BlockClientCommand(null, "agent.example"), AdminArguments.Parse(["block-client", "--host", "agent.example"]).Command);
        Assert.Equal(new ListClientsCommand(true), AdminArguments.Parse(["list-clients", "--blocked"]).Command);
    }
}
