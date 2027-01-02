// <copyright file="Program.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.MacOs;

using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Media;
using HNMO.ClientLauncher.Core;

/// <summary>
/// Application entry point supporting macOS <c>HNMO.app</c> desktop GUI launch,
/// <c>hnmo://join?...</c> single-instance IPC forwarding, and headless self-update runner mode.
/// </summary>
public static class Program
{
    /// <summary>
    /// Extracts an <c>hnmo://</c> URI from command-line arguments, if supplied.
    /// </summary>
    /// <param name="args">Command-line arguments.</param>
    /// <returns>The first valid <c>hnmo://</c> URI argument or <c>null</c>.</returns>
    public static string? ExtractJoinUriArg(string[]? args)
    {
        if (args is null)
        {
            return null;
        }

        foreach (var arg in args)
        {
            if (!string.IsNullOrWhiteSpace(arg) &&
                arg.StartsWith($"{UriSchemeRegistrar.Scheme}://", StringComparison.OrdinalIgnoreCase))
            {
                return arg.Trim();
            }
        }

        return null;
    }

    /// <summary>
    /// Configures the Avalonia <see cref="AppBuilder"/> with desktop and macOS platform options.
    /// Exposed for Avalonia designer tooling and headless integration tests.
    /// </summary>
    /// <param name="initialJoinUri">Optional startup <c>hnmo://</c> URI.</param>
    /// <param name="ipc">Optional acquired single-instance IPC handle.</param>
    /// <returns>Configured <see cref="AppBuilder"/>.</returns>
    public static AppBuilder BuildAvaloniaApp(string? initialJoinUri = null, SingleInstanceJoinIpc? ipc = null)
    {
        var builder = AppBuilder.Configure(() => new App(initialJoinUri, ipc))
            .UsePlatformDetect()
            .With(new MacOSPlatformOptions
            {
                ShowInDock = true,
                DisableDefaultApplicationMenuItems = false,
            });
        if (OperatingSystem.IsMacOS())
        {
            builder = builder.With(new FontManagerOptions { DefaultFamilyName = ".AppleSystemUIFont" });
        }

        return builder.LogToTrace();
    }

    /// <summary>
    /// Avalonia designer-friendly overload.
    /// </summary>
    /// <returns>Configured <see cref="AppBuilder"/>.</returns>
    public static AppBuilder BuildAvaloniaApp() => BuildAvaloniaApp(null, null);

    /// <summary>
    /// Main entry point.
    /// </summary>
    /// <param name="args">Process arguments.</param>
    /// <returns>Exit code (<c>0</c> on success).</returns>
    [STAThread]
    public static int Main(string[] args)
    {
        if (HasFlag(args, "--apply-client-update"))
        {
            // CLI headless update mode executes prior to Avalonia SynchronizationContext setup.
#pragma warning disable VSTHRD002
            return RunHeadlessUpdateModeAsync(args).GetAwaiter().GetResult();
#pragma warning restore VSTHRD002
        }

        var joinUri = ExtractJoinUriArg(args);
        var ipc = SingleInstanceJoinIpc.TryAcquirePrimary();
        if (ipc is null)
        {
            var payload = joinUri ?? "ACTIVATE";
            if (SingleInstanceJoinIpc.TrySendToPrimary(payload))
            {
                return 0;
            }

            Console.Error.WriteLine("Could not acquire or reach the single-instance IPC socket; starting launcher window directly.");
        }

        using var incidentHttp = new HttpClient { Timeout = AutoIncidentReporter.DefaultTimeout };
        var userDataDir = HostProfileLoader.GetUserDataDirectory();
        var reporter = AutoIncidentReporter.CreateDefault(incidentHttp, enabledProvider: () => AutoReportPreference.IsEnabled(userDataDir));
        reporter.RegisterUnhandledExceptionHooks();
        var handoffFlushTask = reporter.StartHandoffSpoolFlush();
        try
        {
            var gateResult = LauncherStartupGate.EvaluateDefaultLauncherFolder();
            if (!gateResult.Allowed)
            {
                Console.Error.WriteLine(gateResult.Message);
                return 1;
            }

            var (sealOk, sealMessage) = LauncherStartupGate.VerifyCopyrightMetadataSeal(typeof(Program).Assembly, null, null, reporter);
            if (!sealOk)
            {
                Console.Error.WriteLine(sealMessage);
                return 1;
            }

            BuildAvaloniaApp(joinUri, ipc).StartWithClassicDesktopLifetime(args);
            return 0;
        }
        finally
        {
            AutoIncidentReporter.WaitForHandoffFlushBestEffort(handoffFlushTask);
        }
    }

    private static bool HasFlag(string[] args, string flag)
    {
        foreach (var arg in args)
        {
            if (string.Equals(arg, flag, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static string? GetFlagValue(string[] args, string flag)
    {
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase))
            {
                return args[i + 1];
            }
        }

        return null;
    }

    private static async Task<int> RunHeadlessUpdateModeAsync(string[] args)
    {
        var clientRoot = GetFlagValue(args, "--client-root") ?? HostProfileLoader.ResolveClientDataDirectory();
        var manifestUrl = GetFlagValue(args, "--manifest-url");
        if (string.IsNullOrWhiteSpace(manifestUrl) || !Directory.Exists(clientRoot))
        {
            await Console.Error.WriteLineAsync("Missing --manifest-url or valid --client-root directory.").ConfigureAwait(false);
            return 2;
        }

        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
            var pinDirectory = HostProfileLoader.GetUserDataDirectory(GetFlagValue(args, "--pin-dir"));
            var updateRoot = ClientHostUpdater.ResolveUpdateTargetRoot(clientRoot, pinDirectory);
            Directory.CreateDirectory(updateRoot);
            var plan = await ClientHostUpdater.FetchAndPlanAsync(
                    updateRoot,
                    manifestUrl,
                    http,
                    cancellationToken: CancellationToken.None,
                    pinDirectory: pinDirectory)
                .ConfigureAwait(false);
            if (plan.FilesToUpdate.Count > 0)
            {
                await ClientHostUpdater.ApplyAndResealAsync(updateRoot, plan, http, installedRoot: clientRoot).ConfigureAwait(false);
            }

            return 0;
        }
        catch (Exception exception)
        {
            await Console.Error.WriteLineAsync(ProblemReporter.RedactSensitiveText($"Update failed: {exception.Message}")).ConfigureAwait(false);
            return 1;
        }
    }
}
