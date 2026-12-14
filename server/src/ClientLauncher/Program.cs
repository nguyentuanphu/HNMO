// <copyright file="Program.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher;

using System.Runtime.Versioning;
using System.Windows.Forms;

/// <summary>
/// The static main program.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class Program
{
    /// <summary>
    /// The main entry point for the application.
    /// </summary>
    [STAThread]
    internal static void Main(string[] args)
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        var exePath = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(exePath))
        {
            UriSchemeRegistrar.RegisterPerUser(exePath);
        }

        if (args.Length >= 2 && string.Equals(args[0], "--screenshot-dir", StringComparison.OrdinalIgnoreCase))
        {
            RenderScreenshots(args[1]);
            return;
        }

        using var singleInstance = new System.Threading.Mutex(initiallyOwned: true, name: @"Local\HNMO.ClientLauncher.SingleInstance", out var isPrimaryInstance);
        if (!isPrimaryInstance)
        {
            return;
        }

        JoinRequest? joinRequest = null;
        if (args.Length > 0)
        {
            UriSchemeRegistrar.TryParseJoinUri(args[0], out joinRequest);
        }

        Application.Run(new MainForm(joinRequest));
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
