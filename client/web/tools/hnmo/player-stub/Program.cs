// <copyright file="Program.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.HostStart
{
    using System;
    using System.Diagnostics;
    using System.Globalization;
    using System.IO;
    using System.Reflection;
    using System.Runtime.CompilerServices;
    using System.Text;
    using System.Windows.Forms;

    internal static class Program
    {
        private const string CreditLine = "Powered by HNMO, developed by HenryN";
        private const string CreditLineVi = "Vận hành bởi HNMO, phát triển bởi HenryN";

        [STAThread]
        private static int Main()
        {
            // Register embedded BouncyCastle resolver BEFORE calling any method that references it,
            // so the downloaded single .exe runs in an empty folder with zero sibling DLLs.
            AppDomain.CurrentDomain.AssemblyResolve += ResolveEmbeddedAssembly;
            return RunMain();
        }

        private static Assembly? ResolveEmbeddedAssembly(object sender, ResolveEventArgs args)
        {
            var requested = new AssemblyName(args.Name);
            if (!string.Equals(requested.Name, "BouncyCastle.Cryptography", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("HNMO.HostStart.BouncyCastle.Cryptography.dll");
            if (stream == null)
            {
                return null;
            }

            var bytes = new byte[stream.Length];
            var read = 0;
            while (read < bytes.Length)
            {
                var n = stream.Read(bytes, read, bytes.Length - read);
                if (n <= 0)
                {
                    break;
                }

                read += n;
            }

            return Assembly.Load(bytes);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int RunMain()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            var isVi = string.Equals(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase);
            var credit = isVi ? CreditLineVi : CreditLine;

            var selfPath = Application.ExecutablePath;
            var dir = Path.GetDirectoryName(selfPath) ?? AppDomain.CurrentDomain.BaseDirectory;

            byte[] selfBytes;
            try
            {
                selfBytes = File.ReadAllBytes(selfPath);
            }
            catch (Exception)
            {
                ShowError(isVi ? $"Không thể đọc tệp khởi động này.\n\n{credit}" : $"Could not read this start file.\n\n{credit}");
                return 1;
            }

            if (!HostStartProfile.TryReadTrailer(selfBytes, out var profile, out var profileError) || profile == null)
            {
                ShowError(isVi
                    ? $"Tệp khởi động của server bị hỏng hoặc không hợp lệ ({profileError}).\n\n{credit}"
                    : $"This host start file is invalid or damaged ({profileError}).\n\n{credit}");
                return 2;
            }

            var launcherPath = Path.Combine(dir, "HNMO.exe");
            var manifestPath = Path.Combine(dir, "client-manifest.json");
            var signaturePath = Path.Combine(dir, "client-manifest.sig");
            if (!File.Exists(launcherPath))
            {
                var msg = isVi
                    ? $"Không tìm thấy HNMO.exe cạnh tệp này.\n\nHãy tải launcher HNMO chính thức tại:\n{HostStartProfile.OfficialClientDownloadUrl}\n\nMở trang tải chính thức ngay bây giờ?\n\n{credit}"
                    : $"HNMO.exe was not found next to this file.\n\nDownload the official signed HNMO launcher from:\n{HostStartProfile.OfficialClientDownloadUrl}\n\nOpen the official download page now?\n\n{credit}";
                var prompt = MessageBox.Show(msg, profile.DisplayName, MessageBoxButtons.YesNo, MessageBoxIcon.Information);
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
                    out _))
            {
                ShowError(isVi
                    ? $"Từ chối khởi động: HNMO.exe không vượt qua bước xác minh chữ ký Ed25519 chính thức.\n\nVui lòng tải lại từ {HostStartProfile.OfficialClientDownloadUrl}\n\n{credit}"
                    : $"Refusing to start: HNMO.exe failed official Ed25519 verification.\n\nPlease re-download from {HostStartProfile.OfficialClientDownloadUrl}\n\n{credit}");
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
