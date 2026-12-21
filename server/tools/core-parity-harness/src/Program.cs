// <copyright file="Program.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.CoreParityHarness;

using System.Text.Json;
using HNMO.CoreParityHarness.DbDiff;
using HNMO.CoreParityHarness.Replay;
using HNMO.CoreParityHarness.Vectors;

/// <summary>
/// CLI entrypoint for the HNMO Core parity harness.
/// Exit codes: 0 = pass, 1 = parity mismatch, 2 = guard refusal or invalid usage.
/// </summary>
public static class Program
{
    /// <summary>Runs the CLI with process arguments.</summary>
    public static int Main(string[] args)
        => Run(args, Console.Out, Console.Error, Environment.GetEnvironmentVariable);

    /// <summary>Testable CLI entrypoint with injectable streams and environment reader.</summary>
    public static int Run(
        string[] args,
        TextWriter stdout,
        TextWriter stderr,
        Func<string, string?> getEnvironmentVariable)
    {
        if (args.Length == 0 || IsHelpFlag(args[0]))
        {
            WriteUsage(stdout);
            return args.Length == 0 ? 2 : 0;
        }

        try
        {
            var command = args[0].Trim().ToLowerInvariant();
            var options = ParseOptions(args.Skip(1).ToArray());

            return command switch
            {
                "realms" => RunRealms(stdout),
                "normalization" => RunNormalization(stdout),
                "vector" => RunVector(options, stdout, stderr),
                "replay" => RunReplay(options, stdout, stderr, getEnvironmentVariable),
                "db-diff" => RunDbDiff(options, stdout, stderr),
                _ => FailUsage(stderr, $"Unknown command '{args[0]}'."),
            };
        }
        catch (DeveloperHubGuardException ex)
        {
            stderr.WriteLine(ex.Message);
            return 2;
        }
        catch (Exception ex) when (ex is FormatException or FileNotFoundException or DirectoryNotFoundException or ArgumentException or JsonException)
        {
            stderr.WriteLine($"Error: {ex.Message}");
            return 2;
        }
    }

    private static int RunRealms(TextWriter stdout)
    {
        foreach (var realm in RealmCatalog.All)
        {
            stdout.WriteLine($"{realm.Key}\t{realm.DatabaseName}\t+{realm.PortOffset}\t{realm.DisplayName}");
        }

        return 0;
    }

    private static int RunNormalization(TextWriter stdout)
    {
        stdout.WriteLine("[packet-replay allowlist]");
        foreach (var line in PacketNormalizationPolicy.Default.DescribeAllowlist())
        {
            stdout.WriteLine($"  - {line}");
        }

        stdout.WriteLine("[db-diff allowlist]");
        foreach (var line in DbSnapshotNormalizationPolicy.Default.DescribeAllowlist())
        {
            stdout.WriteLine($"  - {line}");
        }

        return 0;
    }

    private static int RunVector(Dictionary<string, string> options, TextWriter stdout, TextWriter stderr)
    {
        var path = RequireOption(options, "--vectors");
        var realms = RealmCatalog.ParseSelection(options.GetValueOrDefault("--realm", "all"));
        options.TryGetValue("--handler", out var defaultHandler);

        var runner = BuiltInVectorHandlers.RegisterAll(new VectorRunner());
        var suites = VectorRunner.LoadFromPath(path);
        var report = runner.Run(suites, realms, defaultHandler);

        stdout.WriteLine($"Vectors executed: {report.TotalExecuted}, passed: {report.PassedCount}, mismatches: {report.Mismatches.Count}");
        foreach (var mismatch in report.Mismatches)
        {
            stderr.WriteLine(mismatch.ToString());
        }

        return report.Success ? 0 : 1;
    }

    private static int RunReplay(
        Dictionary<string, string> options,
        TextWriter stdout,
        TextWriter stderr,
        Func<string, string?> getEnvironmentVariable)
    {
        DeveloperHubGuard.EnsureOff(getEnvironmentVariable);

        var oldPath = RequireOption(options, "--old");
        var newPath = RequireOption(options, "--new");
        var realmSelector = options.GetValueOrDefault("--realm", "all");
        var realms = RealmCatalog.ParseSelection(realmSelector);
        var format = options.GetValueOrDefault("--format", "auto");
        var policy = LoadPacketPolicy(options.GetValueOrDefault("--rules"));

        var oldFrames = PacketFrameReader.LoadFromFile(oldPath, format, PacketDirection.S2C);
        var newFrames = PacketFrameReader.LoadFromFile(newPath, format, PacketDirection.S2C);

        var runner = new PacketReplayRunner(policy, getEnvironmentVariable);
        var anyMismatch = false;
        foreach (var realm in realms)
        {
            var report = runner.CompareFrames(Path.GetFileName(oldPath), realm, oldFrames, newFrames);
            stdout.WriteLine($"Replay [{RealmCatalog.Get(realm).Key}]: oldS2C={report.OldS2CFrameCount}, newS2C={report.NewS2CFrameCount}, bytesCompared={report.ComparedByteCount}, mismatches={report.Mismatches.Count}");
            foreach (var mismatch in report.Mismatches)
            {
                anyMismatch = true;
                stderr.WriteLine(mismatch.ToString());
            }
        }

        return anyMismatch ? 1 : 0;
    }

    private static int RunDbDiff(Dictionary<string, string> options, TextWriter stdout, TextWriter stderr)
    {
        var realms = RealmCatalog.ParseSelection(options.GetValueOrDefault("--realm", "all"));
        var mode = options.GetValueOrDefault("--mode", "both").Trim().ToLowerInvariant();
        var includeSchema = mode is "schema" or "schema-only" or "both";
        var includeData = mode is "data" or "data-only" or "both";
        if (!includeSchema && !includeData)
        {
            throw new FormatException($"Unknown --mode '{mode}'. Expected: schema, data, or both.");
        }

        var pkMap = LoadPrimaryKeyMap(options.GetValueOrDefault("--pk-map"));
        var policy = LoadDbPolicy(options.GetValueOrDefault("--rules"));
        var runner = new DbSnapshotDiffRunner(policy);

        var reports = new List<DbDiffReport>();
        if (options.TryGetValue("--old-dir", out var oldDir) && options.TryGetValue("--new-dir", out var newDir))
        {
            reports.AddRange(runner.CompareDirectories(realms, oldDir, newDir, includeSchema, includeData, pkMap));
        }
        else
        {
            var oldPath = RequireOption(options, "--old");
            var newPath = RequireOption(options, "--new");
            if (realms.Count != 1)
            {
                throw new FormatException("Single-file db-diff requires a single --realm (s6, s9, arena, or classic). Use --old-dir/--new-dir for --realm all.");
            }

            if (includeSchema && includeData)
            {
                throw new FormatException("Single-file db-diff requires --mode schema or --mode data. Use --old-dir/--new-dir for --mode both.");
            }

            var diffMode = includeSchema ? DbSnapshotMode.SchemaOnly : DbSnapshotMode.DataOnly;
            reports.Add(runner.CompareFiles(realms[0], diffMode, oldPath, newPath, pkMap));
        }

        var anyMismatch = false;
        foreach (var report in reports)
        {
            var modeLabel = report.Mode == DbSnapshotMode.SchemaOnly ? "schema-only" : "data-only";
            stdout.WriteLine($"DB Diff [{report.DatabaseName} / {modeLabel}]: old={report.OldEntryCount}, new={report.NewEntryCount}, mismatches={report.Mismatches.Count}");
            foreach (var mismatch in report.Mismatches)
            {
                anyMismatch = true;
                stderr.WriteLine(mismatch.ToString());
            }
        }

        return anyMismatch ? 1 : 0;
    }

    private static PacketNormalizationPolicy LoadPacketPolicy(string? rulesPath)
    {
        if (string.IsNullOrWhiteSpace(rulesPath))
        {
            return PacketNormalizationPolicy.Default;
        }

        var json = File.ReadAllText(rulesPath);
        var rules = JsonSerializer.Deserialize<List<PacketByteMaskRule>>(json, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        }) ?? [];
        return PacketNormalizationPolicy.WithByteRules(rules.ToArray());
    }

    private static DbSnapshotNormalizationPolicy LoadDbPolicy(string? rulesPath)
    {
        if (string.IsNullOrWhiteSpace(rulesPath))
        {
            return DbSnapshotNormalizationPolicy.Default;
        }

        var json = File.ReadAllText(rulesPath);
        var rules = JsonSerializer.Deserialize<List<DbDataColumnRule>>(json, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        }) ?? [];
        return DbSnapshotNormalizationPolicy.WithColumnRules(rules.ToArray());
    }

    private static Dictionary<string, string[]>? LoadPrimaryKeyMap(string? pkMapPath)
    {
        if (string.IsNullOrWhiteSpace(pkMapPath))
        {
            return null;
        }

        var json = File.ReadAllText(pkMapPath);
        return JsonSerializer.Deserialize<Dictionary<string, string[]>>(json, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        });
    }

    private static Dictionary<string, string> ParseOptions(string[] args)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < args.Length; i++)
        {
            var token = args[i];
            if (!token.StartsWith("--", StringComparison.Ordinal))
            {
                throw new FormatException($"Unexpected argument '{token}'.");
            }

            if (i + 1 >= args.Length)
            {
                throw new FormatException($"Option '{token}' is missing a value.");
            }

            map[token] = args[++i];
        }

        return map;
    }

    private static string RequireOption(Dictionary<string, string> options, string key)
    {
        if (options.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value))
        {
            return value;
        }

        throw new FormatException($"Missing required option '{key}'.");
    }

    private static bool IsHelpFlag(string arg)
        => arg is "-h" or "--help" or "help";

    private static int FailUsage(TextWriter stderr, string message)
    {
        stderr.WriteLine(message);
        WriteUsage(stderr);
        return 2;
    }

    private static void WriteUsage(TextWriter writer)
    {
        writer.WriteLine("HNMO Core Parity Harness");
        writer.WriteLine("Usage:");
        writer.WriteLine("  realms");
        writer.WriteLine("  normalization");
        writer.WriteLine("  vector  --vectors <file-or-dir> [--realm s6|s9|arena|classic|all] [--handler <name>]");
        writer.WriteLine("  replay  --old <file> --new <file> [--realm s6|s9|arena|classic|all] [--format auto|csv|raw|json] [--rules <json>]");
        writer.WriteLine("          (requires HNMO_DEVELOPER_HUB=off)");
        writer.WriteLine("  db-diff [--realm s6|s9|arena|classic|all] [--mode schema|data|both]");
        writer.WriteLine("          (--old <file> --new <file> | --old-dir <dir> --new-dir <dir>) [--pk-map <json>] [--rules <json>]");
        writer.WriteLine("Exit codes: 0 = pass, 1 = mismatch, 2 = safety guard refusal or usage error");
    }
}
