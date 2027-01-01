// <copyright file="Program.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.HostStart
{
    using System;
    using System.Diagnostics;
    using System.IO;
    using System.Reflection;
    using System.Text;
    using System.Windows.Forms;

    internal static class Program
    {
        private const string CreditLine = "Powered by HNMO, developed by HenryN";

        [STAThread]
        private static int Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            var selfPath = Application.ExecutablePath;
            var dir = Path.GetDirectoryName(selfPath) ?? AppDomain.CurrentDomain.BaseDirectory;

            byte[] selfBytes;
            try
            {
                selfBytes = File.ReadAllBytes(selfPath);
            }
            catch (Exception)
            {
                ShowError("Could not read this start file.\n\n" + CreditLine);
                return 1;
            }

            if (!HostStartProfile.TryReadTrailer(selfBytes, out var profile, out var profileError) || profile == null)
            {
                ShowError($"This host start file is invalid or damaged ({profileError}).\n\n{CreditLine}");
                return 2;
            }

            var launcherPath = Path.Combine(dir, "HNMO.exe");
            var manifestPath = Path.Combine(dir, "client-manifest.json");
            var signaturePath = Path.Combine(dir, "client-manifest.sig");
            if (!File.Exists(launcherPath))
            {
                var prompt = MessageBox.Show(
                    $"HNMO.exe was not found next to this file.\n\nDownload the official signed HNMO launcher from:\n{HostStartProfile.OfficialClientDownloadUrl}\n\nOpen the official download page now?\n\n{CreditLine}",
                    profile.DisplayName,
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Information);
                if (prompt == DialogResult.Yes)
                {
                    Process.Start(new ProcessStartInfo(HostStartProfile.OfficialClientDownloadUrl) { UseShellExecute = true });
                }

                return 3;
            }

            var pubKeyPem = ReadEmbeddedPublicKey();
            if (string.IsNullOrWhiteSpace(pubKeyPem)
                || !File.Exists(manifestPath)
                || !File.Exists(signaturePath)
                || !OfficialLauncherVerifier.VerifyLauncherBytes(
                    File.ReadAllBytes(launcherPath),
                    File.ReadAllBytes(manifestPath),
                    File.ReadAllBytes(signaturePath),
                    pubKeyPem!,
                    out var verifyError))
            {
                ShowError($"Refusing to start: HNMO.exe failed official Ed25519 verification.\n\nPlease re-download from {HostStartProfile.OfficialClientDownloadUrl}\n\n{CreditLine}");
                return 4;
            }

            var serverProfilePath = Path.Combine(dir, "hnmo-server.json");
            File.WriteAllText(serverProfilePath, profile.ToServerProfileJson(), new UTF8Encoding(false));

            var startInfo = new ProcessStartInfo
            {
                FileName = launcherPath,
                WorkingDirectory = dir,
                UseShellExecute = false,
            };
            Process.Start(startInfo);
            return 0;
        }

        private static string? ReadEmbeddedPublicKey()
        {
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("HNMO.HostStart.integrity-pub.pem");
            if (stream == null)
            {
                return null;
            }

            using var reader = new StreamReader(stream, Encoding.UTF8);
            return reader.ReadToEnd();
        }

        private static void ShowError(string message)
        {
            MessageBox.Show(message, "HNMO Host Start", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
