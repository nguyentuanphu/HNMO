using System.Diagnostics;
using NUnit.Framework;

namespace HNMO.Launcher.Tests;

/// <summary>
/// Repeatable end-to-end #10b verification harness executing the obfuscated + Ed25519-signed
/// 3-realm (<c>S6 + S9 + Arena</c>) package boot, licence, tamper, live policy, and signed update smoke.
/// Gated by <c>HNMO_RUN_OBFUSCATED_SMOKE=1</c> so default <c>-p:ci=true</c> test runs remain fast
/// and safe on hosts without Obfuscar or Node installed.
/// </summary>
[TestFixture]
[Category("ObfuscatedSmoke")]
public sealed class ObfuscatedSignedSmokeTests
{
    private const int SmokeTimeoutMs = 900_000;

    /// <summary>Runs <c>tools/hnmo/smoke-security-obfuscated.py</c> when <c>HNMO_RUN_OBFUSCATED_SMOKE=1</c>.</summary>
    [Test]
    [Timeout(SmokeTimeoutMs)]
    public void ObfuscatedSignedThreeRealmAndUpdateSmoke_PassesWhenEnabled()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("HNMO_RUN_OBFUSCATED_SMOKE"), "1", StringComparison.Ordinal))
        {
            Assert.Ignore("Set HNMO_RUN_OBFUSCATED_SMOKE=1 to run the full obfuscated + Ed25519-signed 3-realm smoke harness.");
        }

        var repoRoot = FindRepoRoot();
        var script = Path.Combine(repoRoot, "client", "web", "tools", "hnmo", "smoke-security-obfuscated.py");
        Assert.That(File.Exists(script), Is.True, $"Smoke script missing: {script}");

        var python = FindPythonExecutable() ?? throw new IgnoreException("python/python3 not found.");
        var openssl = FindToolExecutable(new[] { "openssl" }, @"C:\Program Files\Git\usr\bin\openssl.exe", @"C:\Program Files\Git\mingw64\bin\openssl.exe");
        var node = FindToolExecutable(new[] { "node" }, @"C:\Program Files\nodejs\node.exe");
        if (openssl is null || node is null)
        {
            Assert.Ignore("openssl or node not found; cannot run obfuscated signed smoke.");
        }

        var psi = new ProcessStartInfo(python)
        {
            WorkingDirectory = repoRoot,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        var extraPath = string.Join(Path.PathSeparator, new[]
        {
            Path.GetDirectoryName(python)!,
            Path.GetDirectoryName(openssl)!,
            Path.GetDirectoryName(node)!,
        });
        psi.Environment["PATH"] = extraPath + Path.PathSeparator + (Environment.GetEnvironmentVariable("PATH") ?? string.Empty);
        psi.ArgumentList.Add(script);

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Could not start smoke script.");
        var stdout = new System.Text.StringBuilder();
        var stderr = new System.Text.StringBuilder();
        proc.OutputDataReceived += (_, e) => { if (e.Data is not null) lock (stdout) stdout.AppendLine(e.Data); };
        proc.ErrorDataReceived += (_, e) => { if (e.Data is not null) lock (stderr) stderr.AppendLine(e.Data); };
        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();
        var exited = false;
        try
        {
            exited = proc.WaitForExit(SmokeTimeoutMs);
            if (!exited)
            {
                try
                {
                    proc.Kill(entireProcessTree: true);
                }
                catch
                {
                    // best effort cleanup
                }

                Assert.Fail($"Obfuscated smoke timed out after {SmokeTimeoutMs} ms.\nSTDOUT:\n{stdout}\nSTDERR:\n{stderr}");
            }

            proc.WaitForExit();
        }
        finally
        {
            if (!exited)
            {
                try
                {
                    if (!proc.HasExited)
                    {
                        proc.Kill(entireProcessTree: true);
                    }
                }
                catch
                {
                    // best effort cleanup
                }
            }
        }
        var outText = stdout.ToString();
        var errText = stderr.ToString();
        TestContext.Out.WriteLine(outText);
        if (!string.IsNullOrWhiteSpace(errText))
        {
            TestContext.Error.WriteLine(errText);
        }

        Assert.That(proc.ExitCode, Is.EqualTo(0), $"Obfuscated signed smoke failed with exit code {proc.ExitCode}.\nSTDOUT:\n{outText}\nSTDERR:\n{errText}");
        Assert.That(outText, Does.Contain("ALL #10b OBFUSCATED + SIGNED CHECKS PASSED"));
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "PROJECT_ID.txt"))
                && Directory.Exists(Path.Combine(dir.FullName, "client", "web", "tools", "hnmo")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate repository root containing PROJECT_ID.txt.");
    }

    private static string? FindPythonExecutable()
    {
        if (FindExecutable("python3", "python") is { } onPath)
        {
            return onPath;
        }

        if (OperatingSystem.IsWindows())
        {
            var localPrograms = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Programs",
                "Python");
            if (Directory.Exists(localPrograms))
            {
                var found = Directory.GetDirectories(localPrograms, "Python*")
                    .OrderByDescending(static p => p, StringComparer.OrdinalIgnoreCase)
                    .Select(static dir => Path.Combine(dir, "python.exe"))
                    .FirstOrDefault(File.Exists);
                if (found is not null)
                {
                    return found;
                }
            }
        }

        return null;
    }

    private static string? FindToolExecutable(IEnumerable<string> names, params string[] fallbackPaths)
        => FindExecutable(names.ToArray()) ?? fallbackPaths.FirstOrDefault(File.Exists);

    private static string? FindExecutable(params string[] names)
    {
        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        var dirs = pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        var exts = OperatingSystem.IsWindows() ? new[] { ".exe", ".cmd", ".bat", string.Empty } : new[] { string.Empty };
        foreach (var dir in dirs)
        {
            foreach (var name in names)
            {
                foreach (var ext in exts)
                {
                    var candidate = Path.Combine(dir, name + ext);
                    if (File.Exists(candidate))
                    {
                        return candidate;
                    }
                }
            }
        }

        return null;
    }
}
