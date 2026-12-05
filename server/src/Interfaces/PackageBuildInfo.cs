// <copyright file="PackageBuildInfo.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;

/// <summary>
/// Which source built an HNMO package: the <c>buildMetadata</c> of its <c>version.json</c> (written by
/// <c>client/web/tools/build-metadata.py</c> and <c>write-update-manifest.py</c>). A folder without it (a package made
/// before build metadata, or a developer's checkout) reads as "Unknown"; reading never throws.
/// </summary>
public sealed partial record PackageBuildInfo
{
    /// <summary>What a package without build metadata shows.</summary>
    public const string LegacyRevision = "Unknown (legacy package)";

    private static PackageBuildInfo? running;

    /// <summary>Gets where the information comes from: <c>metadata</c>, <c>legacy</c>, <c>missing</c> or <c>unreadable</c>.</summary>
    public string Kind { get; init; } = "missing";

    /// <summary>Gets the HNMO version (version.json "version").</summary>
    public string? Version { get; init; }

    /// <summary>Gets the ownership build stamp (version.json "build").</summary>
    public string? BuildStamp { get; init; }

    /// <summary>Gets the id of the build run.</summary>
    public string? BuildId { get; init; }

    /// <summary>Gets the full commit SHA that was checked out; <c>null</c> for an unverified build.</summary>
    public string? CommitSha { get; init; }

    /// <summary>Gets the first 12 digits of <see cref="CommitSha"/>.</summary>
    public string? ShortSha { get; init; }

    /// <summary>Gets when the package was built (ISO 8601, UTC).</summary>
    public string? BuiltAtUtc { get; init; }

    /// <summary>Gets whether the checkout had changes; <c>null</c> for an unverified build.</summary>
    public bool? Dirty { get; init; }

    /// <summary>Gets <c>clean</c>, <c>dirty</c> or <c>unverified</c> (built without git).</summary>
    public string? RevisionState { get; init; }

    /// <summary>Gets <c>local</c> or <c>ci</c>.</summary>
    public string? Source { get; init; }

    /// <summary>Gets the package target (<c>portable</c>, <c>win-x64</c>, ...).</summary>
    public string? PackageTarget { get; init; }

    /// <summary>Gets the system the package is for.</summary>
    public string? Platform { get; init; }

    /// <summary>Gets the processor the package is for.</summary>
    public string? Architecture { get; init; }

    /// <summary>Gets the CI run id, for a CI build.</summary>
    public string? CiRunId { get; init; }

    /// <summary>Gets the CI run attempt, for a CI build.</summary>
    public string? CiRunAttempt { get; init; }

    /// <summary>Gets the event's commit of a CI build when it is not the checked-out one.</summary>
    public string? CiEventSha { get; init; }

    /// <summary>Gets the pull request's head commit of a CI build when it is not the checked-out one.</summary>
    public string? CiPullRequestHeadSha { get; init; }

    /// <summary>Gets the revision as shown after "Build revision:".</summary>
    public string Revision => this.Kind switch
    {
        "metadata" when this.RevisionState == "unverified" => $"UNVERIFIED (built without git) · built {this.BuiltAtUtc} · {this.Source}",
        "metadata" => $"{this.ShortSha}{(this.Dirty == true ? " (DIRTY)" : string.Empty)} · built {this.BuiltAtUtc} · {this.Source}",
        "legacy" => LegacyRevision,
        "unreadable" => "Unknown (version.json can't be read)",
        _ => "Unknown (no version.json: not a packaged build)",
    };

    /// <summary>Gets the line the launcher and the admin panel show.</summary>
    public string BuildLine => "Build revision: " + this.Revision;

    /// <summary>
    /// Gets the build that runs in this process: the folder's version.json as it was when the process started (see
    /// <see cref="CaptureRunning"/>), so a later change on disk shows as installed, not running.
    /// </summary>
    public static PackageBuildInfo Running => Volatile.Read(ref running) ?? CaptureRunning(DefaultFolder());

    /// <summary>The HNMO folder of a packaged program: the folder above the program's own (server/, web/).</summary>
    /// <returns>The folder.</returns>
    public static string DefaultFolder() => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, ".."));

    /// <summary>Reads and keeps the running build once, at the start of the process; later calls keep the first.</summary>
    /// <param name="folder">The HNMO folder.</param>
    /// <returns>The running build.</returns>
    public static PackageBuildInfo CaptureRunning(string folder)
    {
        Interlocked.CompareExchange(ref running, Read(folder), null);
        return running!;
    }

    /// <summary>Reads the build of an HNMO folder (its version.json). Never throws.</summary>
    /// <param name="folder">The HNMO folder.</param>
    /// <returns>The build.</returns>
    public static PackageBuildInfo Read(string folder)
    {
        try
        {
            var file = Path.Combine(folder, "version.json");
            if (!File.Exists(file))
            {
                return new PackageBuildInfo { Kind = "missing" };
            }

            var info = new FileInfo(file);
            return info.Length > 1 << 20 ? new PackageBuildInfo { Kind = "unreadable" } : Parse(File.ReadAllText(file));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return new PackageBuildInfo { Kind = "unreadable" };
        }
    }

    /// <summary>Reads the build from version.json's text. Never throws.</summary>
    /// <param name="versionJson">The text.</param>
    /// <returns>The build.</returns>
    public static PackageBuildInfo Parse(string? versionJson)
    {
        if (string.IsNullOrWhiteSpace(versionJson))
        {
            return new PackageBuildInfo { Kind = "unreadable" };
        }

        try
        {
            using var document = JsonDocument.Parse(versionJson);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return new PackageBuildInfo { Kind = "unreadable" };
            }

            var version = Text(root, "version");
            var stamp = Text(root, "build");
            if (!root.TryGetProperty("buildMetadata", out var meta) || meta.ValueKind == JsonValueKind.Null)
            {
                return new PackageBuildInfo { Kind = "legacy", Version = version, BuildStamp = stamp };
            }

            return FromMetadata(meta, version, stamp) ?? new PackageBuildInfo { Kind = "unreadable", Version = version, BuildStamp = stamp };
        }
        catch (JsonException)
        {
            return new PackageBuildInfo { Kind = "unreadable" };
        }
    }

    /// <summary>Reads a <c>buildMetadata</c> object (as the update hub may also offer it). Never throws.</summary>
    /// <param name="meta">The object.</param>
    /// <param name="version">The version it belongs to.</param>
    /// <param name="stamp">The build stamp it belongs to.</param>
    /// <returns>The build, or <c>null</c> when the object isn't a valid build metadata record.</returns>
    public static PackageBuildInfo? FromMetadata(JsonElement meta, string? version, string? stamp)
    {
        if (meta.ValueKind != JsonValueKind.Object
            || !meta.TryGetProperty("schemaVersion", out var schema) || schema.ValueKind != JsonValueKind.Number || !schema.TryGetInt32(out var schemaVersion) || schemaVersion < 1)
        {
            return null;
        }

        var state = Text(meta, "revisionState");
        var sha = Text(meta, "commitSha");
        var shortSha = Text(meta, "shortSha");
        var built = Text(meta, "builtAtUtc");
        var source = Text(meta, "source");
        bool? dirty = meta.TryGetProperty("dirty", out var d) && d.ValueKind is JsonValueKind.True or JsonValueKind.False ? d.GetBoolean() : null;
        var valid = state switch
        {
            "clean" or "dirty" => sha is not null && ShaPattern().IsMatch(sha) && shortSha is not null && sha.StartsWith(shortSha, StringComparison.Ordinal) && dirty == (state == "dirty"),
            "unverified" => sha is null && dirty is null,
            _ => false,
        };
        if (!valid || built is null || !DateTimeOffset.TryParse(built, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out _) || source is not ("local" or "ci"))
        {
            return null;
        }

        return new PackageBuildInfo
        {
            Kind = "metadata",
            Version = version,
            BuildStamp = stamp,
            BuildId = Text(meta, "buildId"),
            CommitSha = sha,
            ShortSha = shortSha,
            BuiltAtUtc = built,
            Dirty = dirty,
            RevisionState = state,
            Source = source,
            PackageTarget = Text(meta, "packageTarget"),
            Platform = Text(meta, "platform"),
            Architecture = Text(meta, "architecture"),
            CiRunId = Text(meta, "ciRunId"),
            CiRunAttempt = Text(meta, "ciRunAttempt"),
            CiEventSha = Text(meta, "ciEventSha"),
            CiPullRequestHeadSha = Text(meta, "ciPullRequestHeadSha"),
        };
    }

    /// <summary>The text "copy build info" puts on the clipboard: one build, labelled.</summary>
    /// <param name="label">What this build is (Installed, Running, Available).</param>
    /// <returns>The text.</returns>
    public string CopyText(string label)
    {
        var text = new StringBuilder();
        text.Append(label).Append(": HNMO ").Append(this.Version ?? "?").Append('\n');
        text.Append("  ").Append(this.BuildLine).Append('\n');
        if (this.Kind != "metadata")
        {
            return text.ToString();
        }

        text.Append("  Commit: ").Append(this.CommitSha ?? "none (built without git)").Append('\n');
        text.Append("  Build id: ").Append(this.BuildId).Append('\n');
        text.Append("  Built (UTC): ").Append(this.BuiltAtUtc).Append('\n');
        text.Append("  State: ").Append(this.RevisionState).Append(", source: ").Append(this.Source);
        if (this.CiRunId is not null)
        {
            text.Append(" (run ").Append(this.CiRunId).Append(", attempt ").Append(this.CiRunAttempt).Append(')');
        }

        text.Append('\n');
        text.Append("  Target: ").Append(this.PackageTarget).Append(" (").Append(this.Platform).Append(", ").Append(this.Architecture).Append(")\n");
        if (this.CiEventSha is not null)
        {
            text.Append("  CI event commit: ").Append(this.CiEventSha).Append('\n');
        }

        if (this.CiPullRequestHeadSha is not null)
        {
            text.Append("  Pull request head: ").Append(this.CiPullRequestHeadSha).Append('\n');
        }

        return text.ToString();
    }

    private static string? Text(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 and <= 200 } text ? text : null;

    [GeneratedRegex("^[0-9a-f]{40}$")]
    private static partial Regex ShaPattern();
}
