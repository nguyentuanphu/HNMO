using System.Diagnostics;
using NUnit.Framework;

namespace HNMO.Launcher.Tests;

/// <summary>
/// Repeatable end-to-end #10b verification harness executing the obfuscated + Ed25519-signed
/// 3-realm (<c>S6 + S9 + Arena</c>) package boot, licence, <c>Data_S9</c> file-conflict cache, tamper, live policy, and signed update smoke.
/// Gated by <c>HNMO_RUN_OBFUSCATED_SMOKE=1</c> so default <c>-p:ci=true</c> test runs remain fast
/// and safe on hosts without Obfuscar or Node installed.
/// </summary>
[TestFixture]
[Category("ObfuscatedSmoke")]
public sealed class ObfuscatedSignedSmokeTests
{
    private const int SmokeTimeoutMs = 1_200_000;
    private const int SubprocessWaitMs = SmokeTimeoutMs - 60_000;

    /// <summary>Runs <c>tools/hnmo/smoke-security-obfuscated.py</c> when <c>HNMO_RUN_OBFUSCATED_SMOKE=1</c>.</summary>
    [Test]
    [Timeout(SmokeTimeoutMs)]
    public void ObfuscatedSignedThreeRealmAndUpdateSmoke_PassesWhenEnabled()
    {
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var psi = BuildSmokeProcessStartInfo(
            Environment.GetEnvironmentVariable("HNMO_RUN_OBFUSCATED_SMOKE"),
            FindRepoRoot,
            FindPythonExecutable,
            () => FindToolExecutable(
                new[] { "openssl" },
                Path.Combine(programFiles, "Git", "usr", "bin", "openssl.exe"),
                Path.Combine(programFiles, "Git", "mingw64", "bin", "openssl.exe")),
            () => FindToolExecutable(
                new[] { "node" },
                Path.Combine(programFiles, "nodejs", "node.exe")));

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Could not start smoke script.");
        var outputLock = new object();
        var stdout = new System.Text.StringBuilder();
        var stderr = new System.Text.StringBuilder();
        proc.OutputDataReceived += (_, e) =>
        {
            if (e.Data is null)
            {
                return;
            }

            lock (outputLock)
            {
                stdout.AppendLine(e.Data);
            }

            TestContext.Progress.WriteLine($"[smoke-obf] {e.Data}");
        };
        proc.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is null)
            {
                return;
            }

            lock (outputLock)
            {
                stderr.AppendLine(e.Data);
            }

            TestContext.Progress.WriteLine($"[smoke-obf:err] {e.Data}");
        };
        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();
        var sw = Stopwatch.StartNew();
        var exited = false;
        try
        {
            exited = proc.WaitForExit(SubprocessWaitMs);
            if (!exited)
            {
                var hasExitedBeforeKill = proc.HasExited;
                try
                {
                    proc.Kill(entireProcessTree: true);
                    proc.WaitForExit(5_000);
                }
                catch
                {
                    // best effort cleanup
                }

                string outTail;
                string errTail;
                lock (outputLock)
                {
                    outTail = Tail(stdout.ToString(), 8_000);
                    errTail = Tail(stderr.ToString(), 4_000);
                }

                TestContext.Error.WriteLine($"Obfuscated smoke subprocess killed after {sw.Elapsed.TotalSeconds:F1}s (wait limit={SubprocessWaitMs} ms, exitedBeforeKill={hasExitedBeforeKill}).");
                Assert.Fail($"Obfuscated smoke timed out after {SubprocessWaitMs} ms (elapsed={sw.Elapsed.TotalSeconds:F1}s, exitedBeforeKill={hasExitedBeforeKill}).\nSTDOUT TAIL:\n{outTail}\nSTDERR TAIL:\n{errTail}");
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

        string outText;
        string errText;
        lock (outputLock)
        {
            outText = stdout.ToString();
            errText = stderr.ToString();
        }

        TestContext.Out.WriteLine(outText);
        if (!string.IsNullOrWhiteSpace(errText))
        {
            TestContext.Error.WriteLine(errText);
        }

        Assert.That(proc.ExitCode, Is.EqualTo(0), $"Obfuscated signed smoke failed with exit code {proc.ExitCode} after {sw.Elapsed.TotalSeconds:F1}s.\nSTDOUT:\n{Tail(outText, 8_000)}\nSTDERR:\n{Tail(errText, 4_000)}");
        Assert.That(outText, Does.Contain("ALL #10b OBFUSCATED + SIGNED CHECKS PASSED"));
    }

    private static string Tail(string text, int maxChars)
        => text.Length <= maxChars ? text : text[^maxChars..];

    /// <summary>Verifies <c>HNMO_RUN_OBFUSCATED_SMOKE=1</c> fails hard (never ignores) when a required tool is missing.</summary>
    [Test]
    public void ObfuscatedSignedSmoke_WhenEnabledAndToolMissing_FailsHardInsteadOfIgnoring()
    {
        var fakeDir = Path.GetTempPath();
        var fakePy = Path.Combine(fakeDir, "python");
        var fakeSsl = Path.Combine(fakeDir, "openssl");
        var fakeNode = Path.Combine(fakeDir, "node");

        Assert.Throws<IgnoreException>(() =>
            BuildSmokeProcessStartInfo(
                runSmokeFlag: null,
                findRepoRoot: FindRepoRoot,
                findPython: () => null,
                findOpenssl: () => null,
                findNode: () => null));

        var missingPy = Assert.Throws<AssertionException>(() =>
            BuildSmokeProcessStartInfo(
                runSmokeFlag: "1",
                findRepoRoot: FindRepoRoot,
                findPython: () => null,
                findOpenssl: () => fakeSsl,
                findNode: () => fakeNode));
        Assert.That(missingPy!.Message, Does.Contain("python"));

        var missingSsl = Assert.Throws<AssertionException>(() =>
            BuildSmokeProcessStartInfo(
                runSmokeFlag: "1",
                findRepoRoot: FindRepoRoot,
                findPython: () => fakePy,
                findOpenssl: () => null,
                findNode: () => fakeNode));
        Assert.That(missingSsl!.Message, Does.Contain("openssl"));

        var missingNode = Assert.Throws<AssertionException>(() =>
            BuildSmokeProcessStartInfo(
                runSmokeFlag: "1",
                findRepoRoot: FindRepoRoot,
                findPython: () => fakePy,
                findOpenssl: () => fakeSsl,
                findNode: () => null));
        Assert.That(missingNode!.Message, Does.Contain("node"));
    }

    internal static ProcessStartInfo BuildSmokeProcessStartInfo(
        string? runSmokeFlag,
        Func<string> findRepoRoot,
        Func<string?> findPython,
        Func<string?> findOpenssl,
        Func<string?> findNode)
    {
        if (!string.Equals(runSmokeFlag, "1", StringComparison.Ordinal))
        {
            Assert.Ignore("Set HNMO_RUN_OBFUSCATED_SMOKE=1 to run the full obfuscated + Ed25519-signed 3-realm smoke harness.");
        }

        var repoRoot = findRepoRoot();
        var script = Path.Combine(repoRoot, "client", "web", "tools", "hnmo", "smoke-security-obfuscated.py");
        if (!File.Exists(script))
        {
            Assert.Fail($"HNMO_RUN_OBFUSCATED_SMOKE=1 failed: smoke script missing: {script}");
        }

        var python = RequireTool(findPython(), "python/python3");
        var openssl = RequireTool(findOpenssl(), "openssl");
        var node = RequireTool(findNode(), "node");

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
        psi.Environment["PYTHONUNBUFFERED"] = "1";
        psi.Environment["HNMO_DEVELOPER_HUB"] = "off";
        psi.ArgumentList.Add(script);
        return psi;
    }

    private static string RequireTool(string? resolvedPath, string toolName)
    {
        if (string.IsNullOrWhiteSpace(resolvedPath))
        {
            Assert.Fail($"HNMO_RUN_OBFUSCATED_SMOKE=1 requires {toolName}, but no executable was found.");
        }

        return resolvedPath!;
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
