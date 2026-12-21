using System.Reflection;
using System.Runtime.Versioning;
using System.ServiceProcess;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.WindowsServices;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace HNMO.Web;

/// <summary>
/// Extends <see cref="WindowsServiceLifetime"/> so Windows Service Control Manager stop, shutdown,
/// and preshutdown notifications allow realms enough time to save players before terminating.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class HnmoWindowsServiceLifetime : WindowsServiceLifetime
{
    /// <summary>Additional shutdown wait hint requested from Windows SCM (matches HostOptions.ShutdownTimeout).</summary>
    internal const int GracefulShutdownAdditionalTimeMs = 200_000;

    /// <summary>Win32 SERVICE_ACCEPT_PRESHUTDOWN flag reported in SERVICE_STATUS.dwControlsAccepted.</summary>
    internal const int ServiceAcceptPreshutdown = 0x00000100;

    /// <summary>Win32 SERVICE_CONTROL_PRESHUTDOWN control code routed through <see cref="OnCustomCommand"/>.</summary>
    internal const int ServiceControlPreshutdown = 0x0000000F;

    private readonly ILogger<HnmoWindowsServiceLifetime> _logger;
    private int _stopRequested;

    public HnmoWindowsServiceLifetime(
        IHostEnvironment environment,
        IHostApplicationLifetime applicationLifetime,
        ILoggerFactory loggerFactory,
        IOptions<HostOptions> hostOptions,
        IOptions<WindowsServiceLifetimeOptions> windowsServiceOptions)
        : base(environment, applicationLifetime, loggerFactory, hostOptions, windowsServiceOptions)
    {
        this._logger = loggerFactory.CreateLogger<HnmoWindowsServiceLifetime>();
        this.CanShutdown = true;
        if (!TryEnablePreshutdownFlag(this))
        {
            this._logger.LogWarning("Could not enable Windows SERVICE_ACCEPT_PRESHUTDOWN on ServiceBase; falling back to standard stop/shutdown notifications.");
        }
    }

    internal static void ReplaceHostLifetime(IServiceCollection services) =>
        services.Replace(ServiceDescriptor.Singleton<IHostLifetime, HnmoWindowsServiceLifetime>());

    internal static bool TryEnablePreshutdownFlag(ServiceBase service)
    {
        var field = FindAcceptedCommandsField();
        if (field?.GetValue(service) is not int current)
        {
            return false;
        }

        field.SetValue(service, current | ServiceAcceptPreshutdown);
        return true;
    }

    internal static bool HasPreshutdownFlag(ServiceBase service)
    {
        var field = FindAcceptedCommandsField();
        return field?.GetValue(service) is int current && (current & ServiceAcceptPreshutdown) != 0;
    }

    internal static bool ShouldTriggerPreshutdownStop(int command) => command == ServiceControlPreshutdown;

    protected override void OnStop()
    {
        this.RequestGracefulShutdownTime("stop");
        base.OnStop();
    }

    protected override void OnShutdown()
    {
        this.RequestGracefulShutdownTime("shutdown");
        base.OnShutdown();
    }

    protected override void OnCustomCommand(int command)
    {
        if (ShouldTriggerPreshutdownStop(command))
        {
            if (Interlocked.Exchange(ref this._stopRequested, 1) == 0)
            {
                this._logger.LogInformation("Windows SCM preshutdown received; stopping HNMO gracefully before OS shutdown.");
                this.Stop();
            }

            return;
        }

        base.OnCustomCommand(command);
    }

    private static FieldInfo? FindAcceptedCommandsField() =>
        typeof(ServiceBase).GetField("_acceptedCommands", BindingFlags.Instance | BindingFlags.NonPublic)
        ?? typeof(ServiceBase).GetField("acceptedCommands", BindingFlags.Instance | BindingFlags.NonPublic);

    private void RequestGracefulShutdownTime(string reason)
    {
        Interlocked.Exchange(ref this._stopRequested, 1);
        try
        {
            this.RequestAdditionalTime(GracefulShutdownAdditionalTimeMs);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            this._logger.LogWarning(ex, "RequestAdditionalTime({Ms}ms) during Windows service {Reason} was not accepted.", GracefulShutdownAdditionalTimeMs, reason);
        }
    }
}
