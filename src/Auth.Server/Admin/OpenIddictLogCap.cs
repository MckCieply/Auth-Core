using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Auth.Server.Admin;

/// <summary>
/// OpenIddict logs a token's reference identifier (an authorization code) at Trace, so its loggers never reach Trace, whatever the
/// configuration says. The cap sits on the logger factory, below the filter rules, so no rule can win over it.
/// </summary>
public static class OpenIddictLogCap
{
    public static IServiceCollection CapOpenIddictLogging(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        var inner = services.Last(d => d.ServiceType == typeof(ILoggerFactory));
        services.Remove(inner);
        services.AddSingleton<ILoggerFactory>(provider =>
            new CappedFactory(inner.ImplementationFactory is not null
                ? (ILoggerFactory)inner.ImplementationFactory(provider)
                : (ILoggerFactory)ActivatorUtilities.CreateInstance(provider, inner.ImplementationType!)));
        return services;
    }

    private sealed class CappedFactory(ILoggerFactory inner) : ILoggerFactory
    {
        public ILogger CreateLogger(string categoryName)
        {
            var logger = inner.CreateLogger(categoryName);
            return categoryName.StartsWith("OpenIddict", StringComparison.Ordinal) ? new CappedLogger(logger) : logger;
        }

        public void AddProvider(ILoggerProvider provider) => inner.AddProvider(provider);

        public void Dispose() => inner.Dispose();
    }

    private sealed class CappedLogger(ILogger inner) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => inner.BeginScope(state);

        public bool IsEnabled(LogLevel logLevel) => logLevel > LogLevel.Trace && inner.IsEnabled(logLevel);

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel))
            {
                inner.Log(logLevel, eventId, state, exception, formatter);
            }
        }
    }
}
