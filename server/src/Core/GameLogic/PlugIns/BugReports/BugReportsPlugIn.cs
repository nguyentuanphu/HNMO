// <copyright file="BugReportsPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.BugReports;

using System.ComponentModel.DataAnnotations;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Stores bounded, validated player bug reports and automated client error reports.</summary>
[Guid("B9E3A104-6C2D-4F8B-9A15-7D3E4C8B2F54")]
[PlugIn]
[Display(Name = nameof(PlugInResources.BugReportsPlugIn_Name), Description = nameof(PlugInResources.BugReportsPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class BugReportsPlugIn : IFeaturePlugIn, ISupportCustomConfiguration<BugReportsConfiguration>, ISupportDefaultCustomConfiguration
{
    /// <summary>The section key used when storing reports in <see cref="IHnmoStateStore"/>.</summary>
    public const string SectionKey = "bugReports";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private readonly object _sync = new();
    private readonly List<BugReportEntry> _inMemoryReports = [];
    private readonly ConditionalWeakTable<Player, StrongBox<DateTime>> _lastSubmitByPlayer = [];

    /// <inheritdoc />
    public BugReportsConfiguration? Configuration { get; set; } = new();

    /// <summary>Gets or sets an optional durable state store.</summary>
    public IHnmoStateStore? StateStore { get; set; }

    /// <summary>Finds the active <see cref="BugReportsPlugIn"/> registered on <paramref name="context"/>.</summary>
    /// <param name="context">The game context.</param>
    /// <returns>The active plug-in, or <c>null</c> when missing or disabled.</returns>
    public static BugReportsPlugIn? Find(IGameContext context)
    {
        var plugIn = new FeaturePlugInContainer(context.PlugInManager).GetPlugIn<BugReportsPlugIn>();
        return plugIn?.Configuration is { Enabled: false } ? null : plugIn;
    }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new BugReportsConfiguration();

    /// <summary>Validates, rate-limits, and records a report submitted by <paramref name="player"/>.</summary>
    /// <param name="player">The submitting player.</param>
    /// <param name="kind">The report category (<c>bug</c> or <c>auto_error</c>).</param>
    /// <param name="summary">The summary text.</param>
    /// <param name="detail">The report body text.</param>
    /// <param name="utcNow">The current UTC timestamp.</param>
    /// <returns>The submission outcome, error code, and created entry when accepted.</returns>
    public (bool Ok, string Error, BugReportEntry? Entry) Submit(Player player, string kind, string summary, string detail, DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(player);
        var cfg = this.Configuration ?? new BugReportsConfiguration();
        if (!cfg.Enabled)
        {
            return (false, "disabled", null);
        }

        var normalizedSummary = SanitizeText(summary, Math.Clamp(cfg.MaxTextLength, 16, 4096));
        var normalizedDetail = SanitizeText(detail, Math.Clamp(cfg.MaxTextLength, 16, 4096));
        if (normalizedSummary.Length == 0 && normalizedDetail.Length == 0)
        {
            return (false, "empty", null);
        }

        if (normalizedSummary.Length == 0)
        {
            normalizedSummary = normalizedDetail.Length <= 80 ? normalizedDetail : normalizedDetail[..80];
        }

        var now = DateTime.SpecifyKind(utcNow.ToUniversalTime(), DateTimeKind.Utc);
        var minInterval = TimeSpan.FromSeconds(Math.Max(0, cfg.MinSubmitIntervalSeconds));
        var lastBox = this._lastSubmitByPlayer.GetOrCreateValue(player);
        if (minInterval > TimeSpan.Zero && lastBox.Value != DateTime.MinValue && now - lastBox.Value < minInterval)
        {
            return (false, "rate_limited", null);
        }

        var normalizedKind = string.Equals(kind, "auto_error", StringComparison.OrdinalIgnoreCase) ? "auto_error" : "bug";
        var accountName = player.Account?.LoginName ?? string.Empty;
        var characterName = player.SelectedCharacter?.Name ?? string.Empty;
        var entry = new BugReportEntry(
            Guid.NewGuid().ToString("N")[..12],
            normalizedKind,
            accountName,
            characterName,
            normalizedSummary,
            normalizedDetail,
            now);

        var maxStored = Math.Clamp(cfg.MaxStoredReports, 1, 2000);
        if (this.StateStore is { } store)
        {
            store.Update<BugReportsState>(cfg.FileName, SectionKey, existing =>
            {
                var state = existing ?? new BugReportsState();
                state.Reports.Add(entry);
                if (state.Reports.Count > maxStored)
                {
                    state.Reports.RemoveRange(0, state.Reports.Count - maxStored);
                }

                return state;
            });
        }
        else
        {
            lock (this._sync)
            {
                this._inMemoryReports.Add(entry);
                if (this._inMemoryReports.Count > maxStored)
                {
                    this._inMemoryReports.RemoveRange(0, this._inMemoryReports.Count - maxStored);
                }
            }
        }

        lastBox.Value = now;
        return (true, string.Empty, entry);
    }

    /// <summary>Returns the most recent reports submitted by <paramref name="player"/>.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The matching reports ordered newest first.</returns>
    public IReadOnlyList<BugReportEntry> ListForPlayer(Player player)
    {
        ArgumentNullException.ThrowIfNull(player);
        var cfg = this.Configuration ?? new BugReportsConfiguration();
        var accountName = player.Account?.LoginName ?? string.Empty;
        var characterName = player.SelectedCharacter?.Name ?? string.Empty;
        var limit = Math.Clamp(cfg.MaxReportsPerPlayer, 1, 100);

        List<BugReportEntry> snapshot;
        if (this.StateStore is { } store)
        {
            snapshot = [.. store.Read<BugReportsState>(cfg.FileName, SectionKey)?.Reports ?? []];
        }
        else
        {
            lock (this._sync)
            {
                snapshot = [.. this._inMemoryReports];
            }
        }

        return snapshot
            .Where(r => (!string.IsNullOrEmpty(accountName) && string.Equals(r.AccountLoginName, accountName, StringComparison.OrdinalIgnoreCase))
                || (string.IsNullOrEmpty(accountName) && string.Equals(r.CharacterName, characterName, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(r => r.CreatedAtUtc)
            .Take(limit)
            .ToList();
    }

    /// <summary>Serializes the F5:55 bug report response JSON for <paramref name="player"/>.</summary>
    /// <param name="player">The player.</param>
    /// <param name="ok">Whether the request succeeded.</param>
    /// <param name="error">Optional error code.</param>
    /// <param name="reportId">Optional newly created report identifier.</param>
    /// <returns>The JSON payload.</returns>
    public string BuildStateJson(Player player, bool ok, string error = "", string? reportId = null)
    {
        var cfg = this.Configuration ?? new BugReportsConfiguration();
        var reports = this.ListForPlayer(player)
            .Select(r => new
            {
                id = r.Id,
                kind = r.Kind,
                summary = r.Summary,
                createdAtUtc = r.CreatedAtUtc,
            })
            .ToList();

        return JsonSerializer.Serialize(
            new
            {
                enabled = cfg.Enabled,
                ok,
                error,
                reportId = reportId ?? string.Empty,
                reports,
            },
            JsonOptions);
    }

    private static string SanitizeText(string? input, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(Math.Min(input.Length, maxLength));
        foreach (var ch in input)
        {
            if (builder.Length >= maxLength)
            {
                break;
            }

            if (ch == '\r' || ch == '\n' || ch == '\t' || !char.IsControl(ch))
            {
                builder.Append(ch);
            }
        }

        return builder.ToString().Trim();
    }
}
