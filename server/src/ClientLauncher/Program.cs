// <copyright file="Program.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher;

using System.IO;
using System.IO.Pipes;
using System.Net.Http;
using System.Runtime.Versioning;
using System.Text;
using System.Windows.Forms;
using HNMO.ClientLauncher.Core;

/// <summary>
/// The static main program.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class Program
{
    private const string SingleInstanceMutexName = @"Local\HNMO.ClientLauncher.SingleInstance";
    private const string SingleInstancePipeName = "HNMO.ClientLauncher.JoinIpc";

    /// <summary>
    /// The main entry point for the application.
    /// </summary>
    [STAThread]
    internal static void Main(string[] args)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        if (args.Length >= 2 && string.Equals(args[0], "--apply-client-update", StringComparison.OrdinalIgnoreCase))
        {
            var planPath = args[1];
            var waitPid = 0;
            var relaunchAfter = true;
            for (var i = 2; i < args.Length; i++)
            {
                if (string.Equals(args[i], "--wait-pid", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length && int.TryParse(args[i + 1], out var parsedPid))
                {
                    waitPid = parsedPid;
                    i++;
                }
                else if (string.Equals(args[i], "--no-relaunch", StringComparison.OrdinalIgnoreCase))
                {
                    relaunchAfter = false;
                }
            }

#pragma warning disable VSTHRD002 // CLI --apply-client-update runs before any WinForms SynchronizationContext exists.
            Environment.ExitCode = ClientHostUpdater.RunApplyStagedPlanAsync(planPath, waitPid, relaunchAfter).GetAwaiter().GetResult();
#pragma warning restore VSTHRD002
            return;
        }

        if (args.Length >= 2 && string.Equals(args[0], "--screenshot-dir", StringComparison.OrdinalIgnoreCase))
        {
            RenderScreenshots(args[1]);
            return;
        }

        var exePath = Environment.ProcessPath;
        if (ShouldRegisterProtocolForArgs(args, exePath))
        {
            UriSchemeRegistrar.RegisterPerUser(exePath!);
        }

        JoinRequest? joinRequest = null;
        string? relaunchServerKey = null;
        string? relaunchSeason = null;
        if (args.Length > 0 && UriSchemeRegistrar.TryParseJoinUri(args[0], out joinRequest))
        {
            // Keep only the parsed JoinRequest in memory; do not retain raw args[0] with ticket.
        }

        for (var i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], "--relaunch-server", StringComparison.OrdinalIgnoreCase))
            {
                relaunchServerKey = args[i + 1];
                i++;
            }
            else if (string.Equals(args[i], "--relaunch-season", StringComparison.OrdinalIgnoreCase))
            {
                relaunchSeason = args[i + 1];
                i++;
            }
        }

        using var singleInstance = new System.Threading.Mutex(initiallyOwned: true, name: SingleInstanceMutexName, out var isPrimaryInstance);
        if (!isPrimaryInstance)
        {
            if (args.Length > 0 && joinRequest is not null)
            {
                TryForwardJoinUriToPrimary(args[0]);
            }
            else if (!string.IsNullOrWhiteSpace(relaunchServerKey))
            {
                TryForwardJoinUriToPrimary(BrandShortcutService.FormatSelectServerIpcMessage(relaunchServerKey, relaunchSeason));
            }

            return;
        }

        using var incidentHttp = new HttpClient { Timeout = AutoIncidentReporter.DefaultTimeout };
        var reporter = AutoIncidentReporter.CreateDefault(incidentHttp, enabledProvider: () => AutoReportPreference.IsEnabled());
        reporter.RegisterUnhandledExceptionHooks();
        var handoffFlushTask = reporter.StartHandoffSpoolFlush();
        try
        {
            Application.ThreadException += (_, e) =>
            {
                _ = reporter.ReportCrashAsync(e.Exception, "P0");

                // Windows Forms shows its own message only as long as nobody listens; without one the fault goes unnoticed.
                using var dialog = new ThreadExceptionDialog(e.Exception);
                if (dialog.ShowDialog() == DialogResult.Abort)
                {
                    Application.Exit();
                }
            };

            var gateResult = LauncherStartupGate.EvaluateDefaultLauncherFolder();
            if (!gateResult.Allowed)
            {
                MessageBox.Show(gateResult.Message, "HNMO", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            var (sealOk, sealMessage) = LauncherStartupGate.VerifyCopyrightMetadataSeal(typeof(Program).Assembly, null, null, reporter);
            if (!sealOk)
            {
                MessageBox.Show(sealMessage, "HNMO", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            using var form = new MainForm(joinRequest, null, null, relaunchServerKey, relaunchSeason);
            using var pipeCts = new System.Threading.CancellationTokenSource();
            _ = RunJoinPipeServerAsync(form, pipeCts.Token);
            try
            {
                Application.Run(form);
            }
            finally
            {
                pipeCts.Cancel();
            }
        }
        finally
        {
            AutoIncidentReporter.WaitForHandoffFlushBestEffort(handoffFlushTask);
        }
    }

    /// <summary>
    /// Determines whether protocol registration should run for the current startup arguments and executable path.
    /// </summary>
    /// <param name="args">Command-line arguments passed to the launcher process.</param>
    /// <param name="exePath">Full executable path of the current process.</param>
    /// <returns><c>true</c> for normal user-launched instances with a non-staging path; otherwise <c>false</c>.</returns>
    internal static bool ShouldRegisterProtocolForArgs(string[]? args, string? exePath)
    {
        if (args is { Length: >= 2 }
            && (string.Equals(args[0], "--apply-client-update", StringComparison.OrdinalIgnoreCase)
                || string.Equals(args[0], "--screenshot-dir", StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        return UriSchemeRegistrar.ShouldRegisterExecutablePath(exePath);
    }

    private static void TryForwardJoinUriToPrimary(string rawUri)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", SingleInstancePipeName, PipeDirection.Out);
            client.Connect(1500);
            var bytes = Encoding.UTF8.GetBytes(rawUri + "\n");
            client.Write(bytes, 0, bytes.Length);
            client.Flush();
        }
        catch (Exception)
        {
            // Primary instance may be shutting down.
        }
    }

    private static async Task RunJoinPipeServerAsync(MainForm form, System.Threading.CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                using var server = new NamedPipeServerStream(
                    SingleInstancePipeName,
                    PipeDirection.In,
                    1,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous);
                await server.WaitForConnectionAsync(cancellationToken).ConfigureAwait(false);
                using var reader = new StreamReader(server, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
                var line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(line)
                    && !cancellationToken.IsCancellationRequested
                    && form.IsHandleCreated
                    && !form.IsDisposed
                    && !form.Disposing)
                {
                    if (BrandShortcutService.TryParseSelectServerIpcMessage(line, out var serverKey, out var season))
                    {
                        try
                        {
                            form.BeginInvoke(() =>
                            {
                                if (!form.IsDisposed && !form.Disposing)
                                {
                                    form.ReceiveExternalServerSelection(serverKey, season);
                                }
                            });
                        }
                        catch (InvalidOperationException)
                        {
                            // Primary form handle closed or disposed while forwarding selection.
                        }
                    }
                    else if (UriSchemeRegistrar.TryParseJoinUri(line, out var forwarded) && forwarded is not null)
                    {
                        try
                        {
                            form.BeginInvoke(() =>
                            {
                                if (!form.IsDisposed && !form.Disposing)
                                {
                                    form.ReceiveExternalJoinRequest(forwarded);
                                }
                            });
                        }
                        catch (InvalidOperationException)
                        {
                            // Primary form handle closed or disposed while forwarding join URI.
                        }
                    }
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception)
            {
                // Keep listening for subsequent join links.
            }
        }
    }

    private static void RenderScreenshots(string outputDir)
    {
        System.IO.Directory.CreateDirectory(outputDir);
        var sampleJoin = new JoinRequest("play.hnmo.au", 44406, "HNMO Australia", "s6", "https://play.hnmo.au", "sample-1");
        using var form = new MainForm(sampleJoin);
        form.ShowInTaskbar = false;
        form.StartPosition = FormStartPosition.Manual;
        form.Location = new System.Drawing.Point(-32000, -32000);
        form.Show();
        Application.DoEvents();
        using (var bmp = new System.Drawing.Bitmap(form.Width, form.Height))
        {
            form.DrawToBitmap(bmp, new System.Drawing.Rectangle(0, 0, form.Width, form.Height));
            bmp.Save(System.IO.Path.Combine(outputDir, "launcher-en.png"), System.Drawing.Imaging.ImageFormat.Png);
        }

        form.SetLanguage("vi");
        Application.DoEvents();
        using (var bmpVi = new System.Drawing.Bitmap(form.Width, form.Height))
        {
            form.DrawToBitmap(bmpVi, new System.Drawing.Rectangle(0, 0, form.Width, form.Height));
            bmpVi.Save(System.IO.Path.Combine(outputDir, "launcher-vi.png"), System.Drawing.Imaging.ImageFormat.Png);
        }
    }
}
