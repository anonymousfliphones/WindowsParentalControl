using Microsoft.Extensions.Hosting.WindowsServices;
using ParentalControl.Core.Data;
using ParentalControl.Core.Logging;
using ParentalControl.Service;

DatabaseManager.Initialize();
var logger = LoggingConfig.CreateLogger("Service");
logger.Information("Parental Control Service starting");

// Safe Mode: Remote Desktop Services isn't running, so only the Safe Mode guard runs.
if (SafeModeGuard.IsSafeMode)
{
    var safeBuilder = Host.CreateApplicationBuilder(args);
    safeBuilder.Services.AddWindowsService(o => o.ServiceName = "ParentalControl.Service");
    safeBuilder.Services.AddSingleton(logger);
    safeBuilder.Services.AddHostedService<SafeModeGuard>();
    safeBuilder.Build().Run();
    return;
}

var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddSingleton(logger);
builder.Services.AddSingleton<TrustedClock>();
builder.Services.AddSingleton<SessionTracker>();
builder.Services.AddSingleton<EnforcementState>();
builder.Services.AddHostedService<UsageMonitorWorker>();
builder.Services.AddHostedService<GrantPipeServer>();
builder.Services.AddSingleton<UpdateWorker>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<UpdateWorker>());
builder.Services.AddSingleton<IHostLifetime>(sp =>
{
    var env = sp.GetRequiredService<IHostEnvironment>();
    var appLifetime = sp.GetRequiredService<IHostApplicationLifetime>();
    var loggerFactory = sp.GetRequiredService<ILoggerFactory>();
    var hostOptions = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<HostOptions>>();
    var serviceOptions = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<WindowsServiceLifetimeOptions>>();
    var sessionTracker = sp.GetRequiredService<SessionTracker>();
    var enforcementState = sp.GetRequiredService<EnforcementState>();
    var trustedClock = sp.GetRequiredService<TrustedClock>();
    var serilogLogger = sp.GetRequiredService<Serilog.ILogger>();

    return new ParentalControlServiceLifetime(
        env, appLifetime, loggerFactory, hostOptions, serviceOptions, sessionTracker, enforcementState, trustedClock, serilogLogger);
});

var host = builder.Build();

var sessionTracker = host.Services.GetRequiredService<SessionTracker>();
sessionTracker.Initialize();

host.Run();
