using Auth.Server.Audit;

namespace Auth.Server.Tenancy;

public static class TenancyServices
{
    /// <summary>
    /// The registrations shared by the host and the operator commands: what decides which manifest is active, and the
    /// services that work on companies, members and invitations.
    /// </summary>
    public static IServiceCollection AddTenancy(this IServiceCollection services, IConfiguration configuration, string contentRoot)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton(ManifestSettings.Load(configuration, contentRoot));
        services.AddSingleton<ManifestHolder>();
        services.AddSingleton<ManifestActivator>();
        // The audit writer needs the request's client address; the operator CLI has no request, and the accessor then says so.
        services.AddHttpContextAccessor();
        services.AddScoped<AuditLog>();
        services.AddScoped<CompanyService>();
        services.AddScoped<CompanyDeletionService>();
        services.AddScoped<AccountDeletion>();
        services.AddScoped<MembershipReader>();
        services.AddScoped<CompanyGuard>();
        services.AddScoped<InvitationService>();
        services.AddScoped<InviteAcceptance>();
        services.AddScoped<MemberService>();
        services.AddScoped<Auth.Server.Agents.AgentGrantRevoker>();
        services.AddScoped<RoleService>();
        services.AddScoped<OperatorCommands>();
        // Spec 0020: the key commands, shared by the CLI and the server's tests.
        services.AddScoped<Auth.Server.ApiKeys.ApiKeyCommands>();
        services.AddScoped<Auth.Server.ApiKeys.OrgKeyService>();
        // Spec 0023: the client commands, run from the CLI whatever the manifest says. The store is registered here for the host and the CLI alike.
        services.AddScoped<Auth.Server.Agents.AgentClientStore>();
        services.AddScoped<Auth.Server.Agents.AgentClientCommands>();
        return services;
    }
}
