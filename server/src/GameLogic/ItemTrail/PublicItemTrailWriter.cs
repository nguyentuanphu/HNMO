// <copyright file="PublicItemTrailWriter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.ItemTrail;

using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Channels;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.FunMode;
using HNMO.GameLogic.Inspect;
using HNMO.GameLogic.LiveReload;
using HNMO.Integrity;

/// <summary>
/// Records high-value public item trail events (<c>SIT-AE-01</c>) to daily rotating JSONL files
/// and a bounded in-memory tail ring buffer behind a 2-layer fail-closed gate
/// (<c>public_item_trail</c> Hub switch AND host per-season <c>Enabled</c> toggle, both DEFAULT OFF).
/// </summary>
public sealed class PublicItemTrailWriter : IAsyncDisposable, IDisposable
{
    /// <summary>Hub feature policy switch key (DEFAULT OFF, fail-closed).</summary>
    public const string FeatureSwitchKey = "public_item_trail";

    /// <summary>Maximum recent entries kept in the per-realm in-memory tail ring buffer.</summary>
    public const int MaxRingBufferEntries = 500;

    /// <summary>Maximum entries written per realm per UTC day.</summary>
    public const int MaxEntriesPerDay = 20_000;

    /// <summary>Maximum JSONL file size in bytes per realm per UTC day (10 MB).</summary>
    public const long MaxBytesPerDay = 10L * 1024L * 1024L;

    /// <summary>Minimum retention days.</summary>
    public const int MinRetentionDays = 1;

    /// <summary>Maximum retention days.</summary>
    public const int MaxRetentionDays = 30;

    /// <summary>Default retention days.</summary>
    public const int DefaultRetentionDays = 7;

    /// <summary>Bounded async queue capacity so the GameServer loop never stalls on slow disks.</summary>
    public const int MaxQueuedWrites = 4096;

    /// <summary>Allowlisted realm keys.</summary>
    public static readonly IReadOnlySet<string> AllowedRealms = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "s6",
        "s9",
        "classic",
        "arena",
    };

    /// <summary>Allowlisted event categories.</summary>
    public static readonly IReadOnlySet<string> AllowedEventTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "pickup",
        "drop",
        "box",
        "craft",
        "upgrade",
        "resonance",
        "boss",
        "pk",
    };

    private static readonly TimeSpan DisposeDrainTimeout = TimeSpan.FromSeconds(5);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
    };

    private static readonly Lock DefaultSync = new();
    private static PublicItemTrailWriter? _defaultInstance;

    private readonly string _baseDirectory;
    private readonly IPublicItemTrailConfigStore _configStore;
    private readonly Func<bool> _isHubEnabled;
    private readonly Func<DateTimeOffset> _utcNow;
    private readonly Channel<QueuedTrailWrite> _writeChannel;
    private readonly Task _consumerTask;
    private readonly ConcurrentDictionary<string, RealmRingBuffer> _ringBuffers = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, DailyCapState> _dailyCaps = new(StringComparer.OrdinalIgnoreCase);
    private readonly CancellationTokenSource _disposeCts = new();
    private int _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="PublicItemTrailWriter"/> class.
    /// </summary>
    /// <param name="baseDirectory">Root directory for rotating JSONL storage (e.g. <c>save/item-trail</c>).</param>
    /// <param name="configStore">Per-season host configuration store (default OFF).</param>
    /// <param name="isHubEnabled">Optional Hub switch evaluator (defaults to <see cref="HostChoiceFeatures"/>: open unless the hub closed <c>public_item_trail</c>).</param>
    /// <param name="utcNow">Optional UTC clock for deterministic testing.</param>
    public PublicItemTrailWriter(
        string? baseDirectory = null,
        IPublicItemTrailConfigStore? configStore = null,
        Func<bool>? isHubEnabled = null,
        Func<DateTimeOffset>? utcNow = null)
    {
        this._baseDirectory = string.IsNullOrWhiteSpace(baseDirectory)
            ? Path.Combine(Directory.GetCurrentDirectory(), "save", "item-trail")
            : Path.GetFullPath(baseDirectory);
        this._configStore = configStore ?? new InMemoryPublicItemTrailConfigStore();
        this._isHubEnabled = isHubEnabled ?? (() => HostChoiceFeatures.IsOpen(FeatureSwitchKey, DeveloperHub.EvaluateFeaturePolicy()));
        this._utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);

        this._writeChannel = Channel.CreateBounded<QueuedTrailWrite>(new BoundedChannelOptions(MaxQueuedWrites)
        {
            SingleReader = true,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.DropWrite,
        });

        this._consumerTask = Task.Run(() => this.ConsumeQueueAsync(this._disposeCts.Token));
    }

    /// <summary>
    /// Gets the process-wide default <see cref="PublicItemTrailWriter"/> backed by <see cref="PersistedPublicItemTrailConfigStore"/>.
    /// </summary>
    public static PublicItemTrailWriter Default
    {
        get
        {
            var current = Volatile.Read(ref _defaultInstance);
            if (current is not null)
            {
                return current;
            }

            lock (DefaultSync)
            {
                return _defaultInstance ??= new PublicItemTrailWriter(configStore: new PersistedPublicItemTrailConfigStore());
            }
        }
    }

    /// <summary>Configures the process-wide default <see cref="PublicItemTrailWriter"/> instance.</summary>
    /// <param name="writer">The writer instance to use as default.</param>
    public static void ConfigureDefault(PublicItemTrailWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        lock (DefaultSync)
        {
            _defaultInstance = writer;
        }
    }

    /// <summary>
    /// Records a live high-value item trail event when both Hub (<c>public_item_trail</c>) and Host toggles are ON.
    /// Fast-paths to <see langword="false"/> with zero item extraction when disabled.
    /// </summary>
    /// <param name="player">The player involved in the event, if any.</param>
    /// <param name="item">The item involved in the event.</param>
    /// <param name="eventType">The event category (<c>pickup</c>, <c>drop</c>, <c>box</c>, <c>craft</c>, <c>upgrade</c>, <c>resonance</c>, <c>boss</c>, <c>pk</c>).</param>
    /// <param name="sourceLabel">Human-readable source label.</param>
    /// <param name="realmKey">Optional realm key override (defaults to active season).</param>
    /// <returns><see langword="true"/> if enqueued; otherwise <see langword="false"/>.</returns>
    public static bool RecordEvent(
        Player? player,
        Item? item,
        string eventType,
        string sourceLabel,
        string? realmKey = null)
    {
        if (item?.Definition is null)
        {
            return false;
        }

        var writer = Default;
        var resolvedRealm = string.IsNullOrWhiteSpace(realmKey)
            ? HNMO.Interfaces.HnmoSeasonInstance.Current
            : realmKey;
        if (!TryNormalizeRealm(resolvedRealm, out var normalizedRealm) || !writer.IsActiveForRealm(normalizedRealm))
        {
            return false;
        }

        var extracted = InspectItemExtractor.Extract(item);
        return writer.TryEnqueue(new PublicItemTrailRecordInput
        {
            RealmKey = normalizedRealm,
            EventType = eventType,
            CharacterName = player?.SelectedCharacter?.Name ?? string.Empty,
            SourceLabel = sourceLabel,
            Item = item,
            ItemGroup = extracted.ItemGroup,
            ItemNumber = extracted.ItemNumber,
            ItemNameEn = extracted.NameEn,
            ItemNameVi = extracted.NameVi,
            UpgradeLevel = extracted.UpgradeLevel,
            HasSkill = extracted.HasSkill,
            HasLuck = extracted.HasLuck,
            AdditionalOptionLevel = extracted.AdditionalOptionLevel,
            ExcellentOptions = extracted.ExcellentOptions,
            AncientSetName = extracted.AncientSetName,
            HarmonyOption = extracted.HarmonyOption,
            Has380Option = extracted.Has380Option,
            SocketOptions = extracted.SocketOptions,
        });
    }

    /// <summary>
    /// Returns whether the 2-layer fail-closed gate is active for <paramref name="realmKey"/>:
    /// <c>hubPolicy.IsEnabled("public_item_trail") &amp;&amp; hostConfig[realm].Enabled</c>.
    /// </summary>
    /// <param name="realmKey">The realm key.</param>
    /// <returns><see langword="true"/> only when both Hub and Host toggles are enabled.</returns>
    public bool IsActiveForRealm(string? realmKey)
    {
        if (!TryNormalizeRealm(realmKey, out var normalizedRealm))
        {
            return false;
        }

        // The host's switch first: this is asked for every dropped item, and the policy of the hub costs more.
        return this._configStore.GetSeasonConfig(normalizedRealm).Enabled && this._isHubEnabled();
    }

    /// <summary>
    /// Gets the current host configuration for <paramref name="realmKey"/>.
    /// </summary>
    /// <param name="realmKey">The realm key.</param>
    /// <returns>The season configuration (defaults to <c>Enabled = false</c>).</returns>
    public PublicItemTrailSeasonConfig GetSeasonConfig(string? realmKey)
    {
        if (!TryNormalizeRealm(realmKey, out var normalizedRealm))
        {
            return new PublicItemTrailSeasonConfig();
        }

        return this._configStore.GetSeasonConfig(normalizedRealm);
    }

    /// <summary>
    /// Updates the host configuration for <paramref name="realmKey"/>.
    /// </summary>
    /// <param name="realmKey">The realm key.</param>
    /// <param name="config">The new configuration.</param>
    public void SetSeasonConfig(string realmKey, PublicItemTrailSeasonConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        if (!TryNormalizeRealm(realmKey, out var normalizedRealm))
        {
            throw new ArgumentException($"Unsupported realm '{realmKey}'.", nameof(realmKey));
        }

        this._configStore.SetSeasonConfig(normalizedRealm, new PublicItemTrailSeasonConfig
        {
            Enabled = config.Enabled,
            MaskCharacterNames = config.MaskCharacterNames,
            RetentionDays = Math.Clamp(config.RetentionDays, MinRetentionDays, MaxRetentionDays),
        });
    }

    /// <summary>
    /// Enqueues a high-value item trail event without blocking the caller.
    /// Returns <see langword="false"/> immediately if gated off, invalid, or filtered out as low-value.
    /// </summary>
    /// <param name="input">The event input.</param>
    /// <returns><see langword="true"/> if accepted into the async write queue.</returns>
    public bool TryEnqueue(PublicItemTrailRecordInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        if (Volatile.Read(ref this._disposed) != 0)
        {
            return false;
        }

        if (!TryNormalizeRealm(input.RealmKey, out var realm))
        {
            return false;
        }

        if (!this.IsActiveForRealm(realm))
        {
            return false;
        }

        if (!TryNormalizeEventType(input.EventType, out var eventType))
        {
            return false;
        }

        var isClassic = LiveConfigReloadService.IsClassicTarget(realm);
        if (isClassic && string.Equals(eventType, "resonance", StringComparison.Ordinal))
        {
            return false;
        }

        if (!IsHighValueEvent(input, eventType))
        {
            return false;
        }

        var timestampUtc = input.TimestampUtc ?? this._utcNow();
        var utcDate = DateOnly.FromDateTime(timestampUtc.UtcDateTime);

        var entry = BuildSanitizedEntry(input, eventType, timestampUtc, isClassic);
        var ring = this._ringBuffers.GetOrAdd(realm, static _ => new RealmRingBuffer());
        ring.Add(entry);

        var retentionDays = Math.Clamp(this._configStore.GetSeasonConfig(realm).RetentionDays, MinRetentionDays, MaxRetentionDays);
        return this._writeChannel.Writer.TryWrite(new QueuedTrailWrite(realm, utcDate, retentionDays, entry));
    }

    /// <summary>
    /// Queries item trail entries for <paramref name="realmKey"/> within the specified filters.
    /// Applies server-side name masking and Classic <c>0.97d</c> purity before returning.
    /// </summary>
    /// <param name="query">The query parameters.</param>
    /// <returns>The query result.</returns>
    public PublicItemTrailQueryResult Query(PublicItemTrailQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);

        if (!TryNormalizeRealm(query.RealmKey, out var realm))
        {
            return new PublicItemTrailQueryResult();
        }

        var seasonConfig = this._configStore.GetSeasonConfig(realm);
        var retentionDays = Math.Clamp(seasonConfig.RetentionDays, MinRetentionDays, MaxRetentionDays);
        var maskNames = seasonConfig.MaskCharacterNames;
        var isClassic = LiveConfigReloadService.IsClassicTarget(realm);

        var today = DateOnly.FromDateTime(this._utcNow().UtcDateTime);
        var minDate = today.AddDays(-(retentionDays - 1));
        var fromDate = query.FromDate ?? minDate;
        var toDate = query.ToDate ?? today;

        if (fromDate < minDate)
        {
            fromDate = minDate;
        }

        if (toDate > today)
        {
            toDate = today;
        }

        if (fromDate > toDate)
        {
            return new PublicItemTrailQueryResult
            {
                MaskedNames = maskNames,
                Page = Math.Max(1, query.Page),
                Limit = Math.Clamp(query.Limit, 1, 100),
                Total = 0,
                Items = [],
            };
        }

        if (toDate.DayNumber - fromDate.DayNumber >= MaxRetentionDays)
        {
            fromDate = toDate.AddDays(-(MaxRetentionDays - 1));
        }

        var eventFilter = string.IsNullOrWhiteSpace(query.EventType) || string.Equals(query.EventType, "all", StringComparison.OrdinalIgnoreCase)
            ? null
            : query.EventType.Trim().ToLowerInvariant();

        if (isClassic && string.Equals(eventFilter, "resonance", StringComparison.Ordinal))
        {
            return new PublicItemTrailQueryResult
            {
                MaskedNames = maskNames,
                Page = Math.Max(1, query.Page),
                Limit = Math.Clamp(query.Limit, 1, 100),
                Total = 0,
                Items = [],
            };
        }

        // Security invariant: ignore character filter when maskCharacterNames == true to block unmasking brute force.
        var characterFilter = maskNames || string.IsNullOrWhiteSpace(query.CharacterFilter)
            ? null
            : SanitizeDisplayText(query.CharacterFilter);

        var normalizedItemQuery = string.IsNullOrWhiteSpace(query.ItemQuery)
            ? null
            : NormalizeForDiacriticSearch(SanitizeDisplayText(query.ItemQuery));
        if (normalizedItemQuery is { Length: > 60 })
        {
            normalizedItemQuery = normalizedItemQuery[..60];
        }

        var page = Math.Max(1, query.Page);
        var limit = Math.Clamp(query.Limit, 1, 100);
        var skip = (page - 1L) * limit;
        var total = 0;
        var pageItems = new List<PublicItemTrailEntryDto>(limit);

        // Newest first; only one day is in memory at a time.
        foreach (var day in this.LoadDaysNewestFirst(realm, fromDate, toDate))
        {
            foreach (var raw in Enumerable.Reverse(day).OrderByDescending(e => e.TimestampUtc, StringComparer.Ordinal))
            {
                if ((isClassic && string.Equals(raw.EventType, "resonance", StringComparison.OrdinalIgnoreCase))
                    || (eventFilter is not null && !string.Equals(raw.EventType, eventFilter, StringComparison.OrdinalIgnoreCase))
                    || (!string.IsNullOrEmpty(characterFilter) && !raw.CharacterName.Contains(characterFilter, StringComparison.OrdinalIgnoreCase))
                    || (!string.IsNullOrEmpty(normalizedItemQuery) && !MatchesItemQuery(raw.ItemSummary, normalizedItemQuery)))
                {
                    continue;
                }

                if (total >= skip && pageItems.Count < limit)
                {
                    pageItems.Add(ProjectEntryForResponse(raw, maskNames, isClassic));
                }

                total++;
            }
        }

        return new PublicItemTrailQueryResult
        {
            MaskedNames = maskNames,
            Page = page,
            Limit = limit,
            Total = total,
            Items = pageItems,
        };
    }

    /// <summary>
    /// Flushes all currently queued background writes to disk. Primarily used for deterministic testing.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when all queued writes have been processed.</returns>
    public async Task FlushAsync(CancellationToken cancellationToken = default)
    {
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await this._writeChannel.Writer.WriteAsync(new QueuedTrailWrite(string.Empty, default, 0, null, tcs), cancellationToken).ConfigureAwait(false);
        await tcs.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Deletes daily JSONL files older than <paramref name="retentionDays"/> (<c>1..30</c>) for <paramref name="realmKey"/>.
    /// </summary>
    /// <param name="realmKey">The realm key.</param>
    /// <param name="retentionDays">Retention window in days (<c>1..30</c>).</param>
    /// <returns>Number of pruned files.</returns>
    public int PruneExpiredFiles(string realmKey, int retentionDays)
    {
        if (!TryNormalizeRealm(realmKey, out var realm))
        {
            return 0;
        }

        var clampedDays = Math.Clamp(retentionDays, MinRetentionDays, MaxRetentionDays);
        var realmDir = Path.Combine(this._baseDirectory, realm);
        if (!Directory.Exists(realmDir))
        {
            return 0;
        }

        var cutoffDate = DateOnly.FromDateTime(this._utcNow().UtcDateTime).AddDays(-(clampedDays - 1));
        var pruned = 0;

        foreach (var filePath in Directory.EnumerateFiles(realmDir, "*.jsonl", SearchOption.TopDirectoryOnly))
        {
            var fileName = Path.GetFileNameWithoutExtension(filePath);
            if (!DateOnly.TryParseExact(fileName, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var fileDate))
            {
                continue;
            }

            if (fileDate < cutoffDate)
            {
                try
                {
                    File.Delete(filePath);
                    pruned++;
                }
                catch (IOException)
                {
                    // Best-effort pruning; retry on next rotation.
                }
            }
        }

        return pruned;
    }

    /// <summary>
    /// Masks a character name server-side (e.g. <c>KnightDemo</c> -> <c>K***o</c>).
    /// </summary>
    /// <param name="characterName">The raw character name.</param>
    /// <returns>The masked character name.</returns>
    public static string MaskCharacterName(string? characterName)
    {
        var sanitized = SanitizeDisplayText(characterName);
        if (string.IsNullOrEmpty(sanitized))
        {
            return string.Empty;
        }

        if (sanitized.Length == 1)
        {
            return "*";
        }

        if (sanitized.Length == 2)
        {
            return string.Concat(sanitized[0], "*");
        }

        var starCount = Math.Min(3, sanitized.Length - 2);
        return string.Concat(sanitized[0], new string('*', starCount), sanitized[^1]);
    }

    /// <summary>
    /// Evaluates whether an item event is high-value and worth recording (skipping trivial potions/Zen/junk).
    /// </summary>
    /// <param name="input">The trail input.</param>
    /// <param name="normalizedEventType">The normalized event type.</param>
    /// <returns><see langword="true"/> if high-value.</returns>
    public static bool IsHighValueEvent(PublicItemTrailRecordInput input, string normalizedEventType)
    {
        ArgumentNullException.ThrowIfNull(input);

        // Always skip Zen piles (14, 15) and trivial HP/MP/SD/AG potions or town scrolls.
        if (input.ItemGroup == 14 && (input.ItemNumber is >= 0 and <= 10 || input.ItemNumber == 15 || input.ItemNumber is >= 35 and <= 40))
        {
            return false;
        }

        if (normalizedEventType is "box" or "craft" or "resonance" or "boss" or "pk")
        {
            return true;
        }

        if (input.IsNotableItem
            || input.IsFunClone
            || input.UpgradeLevel >= 9
            || input.Has380Option
            || input.ExcellentOptions.Count > 0
            || !string.IsNullOrWhiteSpace(input.AncientSetName)
            || !string.IsNullOrWhiteSpace(input.HarmonyOption)
            || input.SocketOptions.Count > 0)
        {
            return true;
        }

        // Wings (group 12: 0..6, 36..43, >=49) or Chaos Jewel (12, 15).
        if (input.ItemGroup == 12 && (input.ItemNumber is (>= 0 and <= 6) or 15 or (>= 36 and <= 43) or >= 49))
        {
            return true;
        }

        // High-value Jewels & Kundun/Event boxes (group 14: 11, 13, 14, 16, 22, 31, 41..44).
        if (input.ItemGroup == 14 && input.ItemNumber is 11 or 13 or 14 or 16 or 22 or 31 or 41 or 42 or 43 or 44)
        {
            return true;
        }

        return false;
    }

    /// <summary>
    /// Normalizes text for diacritic-insensitive search (including Vietnamese <c>đ/Đ</c>).
    /// </summary>
    /// <param name="value">Input string.</param>
    /// <returns>Lowercase ASCII-folded string.</returns>
    public static string NormalizeForDiacriticSearch(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var decomposed = NormalizeOrKeep(value.Trim(), NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var ch in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            sb.Append(ch switch
            {
                'đ' or 'Đ' => 'd',
                _ => char.ToLowerInvariant(ch),
            });
        }

        return NormalizeOrKeep(sb.ToString(), NormalizationForm.FormC);

        static string NormalizeOrKeep(string text, NormalizationForm form)
        {
            try
            {
                return text.Normalize(form);
            }
            catch (ArgumentException)
            {
                // Half of a surrogate pair (a cut emoji) or U+FFFE: anyone can send it as search text.
                return text;
            }
        }
    }

    /// <summary>
    /// Validates and normalizes a realm key against the strict allowlist (prevents path traversal).
    /// </summary>
    /// <param name="realmKey">Raw realm key.</param>
    /// <param name="normalizedRealm">Normalized lowercase realm key.</param>
    /// <returns><see langword="true"/> if valid.</returns>
    public static bool TryNormalizeRealm(string? realmKey, out string normalizedRealm)
    {
        normalizedRealm = string.Empty;
        if (string.IsNullOrWhiteSpace(realmKey))
        {
            return false;
        }

        var trimmed = realmKey.Trim().ToLowerInvariant();
        if (!AllowedRealms.Contains(trimmed))
        {
            return false;
        }

        normalizedRealm = trimmed;
        return true;
    }

    /// <summary>
    /// Validates and normalizes an event category against the 8 allowlisted categories.
    /// </summary>
    /// <param name="eventType">Raw event type.</param>
    /// <param name="normalizedEventType">Normalized lowercase event type.</param>
    /// <returns><see langword="true"/> if valid.</returns>
    public static bool TryNormalizeEventType(string? eventType, out string normalizedEventType)
    {
        normalizedEventType = string.Empty;
        if (string.IsNullOrWhiteSpace(eventType))
        {
            return false;
        }

        var trimmed = eventType.Trim().ToLowerInvariant();
        if (!AllowedEventTypes.Contains(trimmed))
        {
            return false;
        }

        normalizedEventType = trimmed;
        return true;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref this._disposed, 1) != 0)
        {
            return;
        }

        this._writeChannel.Writer.TryComplete();
        try
        {
            if (!this._consumerTask.Wait(DisposeDrainTimeout))
            {
                this._disposeCts.Cancel();
                this._consumerTask.GetAwaiter().GetResult();
            }
        }
        catch (OperationCanceledException)
        {
            // Expected when drain times out.
        }
        catch (AggregateException ex) when (ex.InnerExceptions.All(e => e is OperationCanceledException))
        {
            // Expected when drain times out.
        }

        this._disposeCts.Dispose();
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref this._disposed, 1) != 0)
        {
            return;
        }

        this._writeChannel.Writer.TryComplete();
        try
        {
            await this._consumerTask.WaitAsync(DisposeDrainTimeout).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            await this._disposeCts.CancelAsync().ConfigureAwait(false);
            try
            {
                await this._consumerTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Expected when drain times out.
            }
        }
        catch (OperationCanceledException)
        {
            // Expected on dispose.
        }

        this._disposeCts.Dispose();
    }

    private async Task ConsumeQueueAsync(CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var item in this._writeChannel.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                if (item.FlushCompletion is not null)
                {
                    item.FlushCompletion.TrySetResult();
                    continue;
                }

                if (item.Entry is null)
                {
                    continue;
                }

                try
                {
                    this.WriteEntryToDisk(item.Realm, item.UtcDate, item.RetentionDays, item.Entry);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // This entry is lost (a full disk, a locked file), but the next ones have to be written again.
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Drain remaining flush completions if any.
            while (this._writeChannel.Reader.TryRead(out var remaining))
            {
                remaining.FlushCompletion?.TrySetCanceled(cancellationToken);
            }
        }
    }

    private void WriteEntryToDisk(string realm, DateOnly utcDate, int retentionDays, PublicItemTrailEntryDto entry)
    {
        var realmDir = Path.Combine(this._baseDirectory, realm);
        Directory.CreateDirectory(realmDir);

        var fileName = $"{utcDate:yyyy-MM-dd}.jsonl";
        var filePath = Path.Combine(realmDir, fileName);
        var capKey = $"{realm}:{fileName}";

        var capState = this._dailyCaps.GetOrAdd(capKey, _ => InitializeCapState(filePath));
        lock (capState.SyncRoot)
        {
            if (capState.Entries >= MaxEntriesPerDay)
            {
                return;
            }

            var jsonLine = JsonSerializer.Serialize(entry, JsonOptions) + "\n";
            var lineBytes = Encoding.UTF8.GetByteCount(jsonLine);

            if (capState.Bytes + lineBytes > MaxBytesPerDay)
            {
                return;
            }

            File.AppendAllText(filePath, jsonLine, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            capState.Entries++;
            capState.Bytes += lineBytes;

            if (!capState.PrunedOnDate)
            {
                capState.PrunedOnDate = true;
                this.PruneExpiredFiles(realm, retentionDays);
            }
        }
    }

    private static DailyCapState InitializeCapState(string filePath)
    {
        if (!File.Exists(filePath))
        {
            return new DailyCapState();
        }

        var info = new FileInfo(filePath);
        var lineCount = 0;
        using (var reader = new StreamReader(filePath, Encoding.UTF8))
        {
            while (reader.ReadLine() is not null)
            {
                lineCount++;
            }
        }

        return new DailyCapState
        {
            Entries = lineCount,
            Bytes = info.Length,
        };
    }

    private IEnumerable<List<PublicItemTrailEntryDto>> LoadDaysNewestFirst(string realm, DateOnly fromDate, DateOnly toDate)
    {
        var found = false;
        for (var date = toDate; date >= fromDate; date = date.AddDays(-1))
        {
            var day = ReadDay(Path.Combine(this._baseDirectory, realm, $"{date:yyyy-MM-dd}.jsonl"));
            if (day.Count > 0)
            {
                found = true;
                yield return day;
            }
        }

        // Fallback to the in-memory tail ring buffer for newly queued items not yet flushed.
        if (!found && this._ringBuffers.TryGetValue(realm, out var ring))
        {
            yield return ring.Snapshot()
                .Where(entry => DateTimeOffset.TryParse(entry.TimestampUtc, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var ts)
                    && DateOnly.FromDateTime(ts.UtcDateTime) is var d && d >= fromDate && d <= toDate)
                .ToList();
        }
    }

    private static List<PublicItemTrailEntryDto> ReadDay(string filePath)
    {
        var loaded = new List<PublicItemTrailEntryDto>();
        try
        {
            // The writer has to be able to append meanwhile; on Windows it couldn't with the default sharing.
            using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            while (reader.ReadLine() is { } line)
            {
                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }

                try
                {
                    if (JsonSerializer.Deserialize<PublicItemTrailEntryDto>(line, JsonOptions) is { ItemSummary.ItemName: not null } dto)
                    {
                        loaded.Add(dto);
                    }
                }
                catch (JsonException)
                {
                    // Skip malformed line defensively.
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // No file for this day, or it can't be read: show the other days.
        }

        return loaded;
    }

    private static bool MatchesItemQuery(PublicItemTrailItemSummaryDto summary, string normalizedQuery)
    {
        var en = NormalizeForDiacriticSearch(summary.ItemName.En);
        if (en.Contains(normalizedQuery, StringComparison.Ordinal))
        {
            return true;
        }

        var vi = NormalizeForDiacriticSearch(summary.ItemName.Vi);
        return vi.Contains(normalizedQuery, StringComparison.Ordinal);
    }

    private static PublicItemTrailEntryDto BuildSanitizedEntry(
        PublicItemTrailRecordInput input,
        string eventType,
        DateTimeOffset timestampUtc,
        bool isClassic)
    {
        var isFunClone = input.IsFunClone || (input.Item is not null && FunCloneTag.IsFunClone(input.Item));

        return new PublicItemTrailEntryDto
        {
            TimestampUtc = timestampUtc.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
            EventType = eventType,
            CharacterName = SanitizeDisplayText(input.CharacterName),
            SourceLabel = SanitizeDisplayText(input.SourceLabel),
            IsFunClone = isFunClone,
            ItemSummary = new PublicItemTrailItemSummaryDto
            {
                ItemGroup = input.ItemGroup,
                ItemNumber = input.ItemNumber,
                ItemName = new InspectLocalizedTextDto
                {
                    En = SanitizeDisplayText(input.ItemNameEn),
                    Vi = string.IsNullOrWhiteSpace(input.ItemNameVi)
                        ? SanitizeDisplayText(input.ItemNameEn)
                        : SanitizeDisplayText(input.ItemNameVi),
                },
                UpgradeLevel = Math.Clamp(input.UpgradeLevel, 0, 15),
                HasSkill = input.HasSkill,
                HasLuck = input.HasLuck,
                AdditionalOptionLevel = Math.Max(0, input.AdditionalOptionLevel),
                ExcellentOptions = input.ExcellentOptions.Select(SanitizeDisplayText).Where(s => s.Length > 0).ToList(),
                AncientSetName = string.IsNullOrWhiteSpace(input.AncientSetName) ? null : SanitizeDisplayText(input.AncientSetName),
                HarmonyOption = isClassic || string.IsNullOrWhiteSpace(input.HarmonyOption) ? null : SanitizeDisplayText(input.HarmonyOption),
                Has380Option = !isClassic && input.Has380Option,
                SocketOptions = isClassic ? [] : input.SocketOptions.Select(SanitizeDisplayText).Where(s => s.Length > 0).ToList(),
                ClassRequirements = input.ClassRequirements.Select(SanitizeDisplayText).Where(s => s.Length > 0).ToList(),
            },
        };
    }

    private static PublicItemTrailEntryDto ProjectEntryForResponse(PublicItemTrailEntryDto source, bool maskNames, bool isClassic)
    {
        return new PublicItemTrailEntryDto
        {
            TimestampUtc = source.TimestampUtc,
            EventType = source.EventType,
            CharacterName = maskNames ? MaskCharacterName(source.CharacterName) : SanitizeDisplayText(source.CharacterName),
            SourceLabel = SanitizeDisplayText(source.SourceLabel),
            IsFunClone = source.IsFunClone,
            ItemSummary = new PublicItemTrailItemSummaryDto
            {
                ItemGroup = source.ItemSummary.ItemGroup,
                ItemNumber = source.ItemSummary.ItemNumber,
                ItemName = new InspectLocalizedTextDto
                {
                    En = SanitizeDisplayText(source.ItemSummary.ItemName.En),
                    Vi = SanitizeDisplayText(source.ItemSummary.ItemName.Vi),
                },
                UpgradeLevel = Math.Clamp(source.ItemSummary.UpgradeLevel, 0, 15),
                HasSkill = source.ItemSummary.HasSkill,
                HasLuck = source.ItemSummary.HasLuck,
                AdditionalOptionLevel = Math.Max(0, source.ItemSummary.AdditionalOptionLevel),
                ExcellentOptions = source.ItemSummary.ExcellentOptions.Select(SanitizeDisplayText).ToList(),
                AncientSetName = string.IsNullOrWhiteSpace(source.ItemSummary.AncientSetName) ? null : SanitizeDisplayText(source.ItemSummary.AncientSetName),
                HarmonyOption = isClassic || string.IsNullOrWhiteSpace(source.ItemSummary.HarmonyOption) ? null : SanitizeDisplayText(source.ItemSummary.HarmonyOption),
                Has380Option = !isClassic && source.ItemSummary.Has380Option,
                SocketOptions = isClassic ? [] : source.ItemSummary.SocketOptions.Select(SanitizeDisplayText).ToList(),
                ClassRequirements = source.ItemSummary.ClassRequirements.Select(SanitizeDisplayText).ToList(),
            },
        };
    }

    private static string SanitizeDisplayText(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(value.Length);
        foreach (var ch in value)
        {
            if (!char.IsControl(ch) && ch is not '<' and not '>')
            {
                sb.Append(ch);
            }
        }

        return sb.ToString().Trim();
    }

    private sealed record QueuedTrailWrite(
        string Realm,
        DateOnly UtcDate,
        int RetentionDays,
        PublicItemTrailEntryDto? Entry,
        TaskCompletionSource? FlushCompletion = null);

    private sealed class RealmRingBuffer
    {
        private readonly object _sync = new();
        private readonly Queue<PublicItemTrailEntryDto> _entries = new();

        public void Add(PublicItemTrailEntryDto entry)
        {
            lock (this._sync)
            {
                this._entries.Enqueue(entry);
                while (this._entries.Count > MaxRingBufferEntries)
                {
                    this._entries.Dequeue();
                }
            }
        }

        public List<PublicItemTrailEntryDto> Snapshot()
        {
            lock (this._sync)
            {
                return [.. this._entries];
            }
        }
    }

    private sealed class DailyCapState
    {
        public object SyncRoot { get; } = new();

        public int Entries { get; set; }

        public long Bytes { get; set; }

        public bool PrunedOnDate { get; set; }
    }
}

/// <summary>Per-season host configuration store for <see cref="PublicItemTrailWriter"/>.</summary>
public interface IPublicItemTrailConfigStore
{
    /// <summary>Gets the configuration for <paramref name="realmKey"/> (defaults to <c>Enabled = false</c>).</summary>
    PublicItemTrailSeasonConfig GetSeasonConfig(string realmKey);

    /// <summary>Sets the configuration for <paramref name="realmKey"/>.</summary>
    void SetSeasonConfig(string realmKey, PublicItemTrailSeasonConfig config);
}

/// <summary>Thread-safe in-memory store for <see cref="PublicItemTrailSeasonConfig"/> (DEFAULT OFF).</summary>
public sealed class InMemoryPublicItemTrailConfigStore : IPublicItemTrailConfigStore
{
    private readonly ConcurrentDictionary<string, PublicItemTrailSeasonConfig> _configs = new(StringComparer.OrdinalIgnoreCase);

    /// <inheritdoc />
    public PublicItemTrailSeasonConfig GetSeasonConfig(string realmKey)
    {
        if (this._configs.TryGetValue(realmKey, out var config))
        {
            return new PublicItemTrailSeasonConfig
            {
                Enabled = config.Enabled,
                MaskCharacterNames = config.MaskCharacterNames,
                RetentionDays = Math.Clamp(config.RetentionDays, PublicItemTrailWriter.MinRetentionDays, PublicItemTrailWriter.MaxRetentionDays),
            };
        }

        return new PublicItemTrailSeasonConfig();
    }

    /// <inheritdoc />
    public void SetSeasonConfig(string realmKey, PublicItemTrailSeasonConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        this._configs[realmKey] = new PublicItemTrailSeasonConfig
        {
            Enabled = config.Enabled,
            MaskCharacterNames = config.MaskCharacterNames,
            RetentionDays = Math.Clamp(config.RetentionDays, PublicItemTrailWriter.MinRetentionDays, PublicItemTrailWriter.MaxRetentionDays),
        };
    }
}

/// <summary>Host per-season configuration DTO for Public Item Trail (Obfuscar-safe, DEFAULT OFF).</summary>
public sealed class PublicItemTrailSeasonConfig
{
    /// <summary>Gets or sets a value indicating whether Public Item Trail is enabled for this season (DEFAULT OFF).</summary>
    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; }

    /// <summary>Gets or sets a value indicating whether character names are masked server-side (DEFAULT OFF).</summary>
    [JsonPropertyName("maskCharacterNames")]
    public bool MaskCharacterNames { get; set; }

    /// <summary>Gets or sets the retention window in days (<c>1..30</c>, default <c>7</c>).</summary>
    [JsonPropertyName("retentionDays")]
    public int RetentionDays { get; set; } = PublicItemTrailWriter.DefaultRetentionDays;
}

/// <summary>Input record for <see cref="PublicItemTrailWriter.TryEnqueue"/>.</summary>
public sealed class PublicItemTrailRecordInput
{
    /// <summary>Gets or sets the realm key (<c>s6</c>, <c>s9</c>, <c>classic</c>, <c>arena</c>).</summary>
    public string RealmKey { get; set; } = "s6";

    /// <summary>Gets or sets the event category (<c>pickup</c>, <c>drop</c>, <c>box</c>, <c>craft</c>, <c>upgrade</c>, <c>resonance</c>, <c>boss</c>, <c>pk</c>).</summary>
    public string EventType { get; set; } = "pickup";

    /// <summary>Gets or sets the character name.</summary>
    public string CharacterName { get; set; } = string.Empty;

    /// <summary>Gets or sets the event source label (e.g. <c>Box of Kundun +5</c>).</summary>
    public string SourceLabel { get; set; } = string.Empty;

    /// <summary>Gets or sets an optional live <see cref="Item"/> to check <see cref="FunCloneTag"/>.</summary>
    public Item? Item { get; set; }

    /// <summary>Gets or sets a value indicating whether the item carries <c>FunCloneTag</c>.</summary>
    public bool IsFunClone { get; set; }

    /// <summary>Gets or sets a value indicating whether this item is explicitly notable even without options.</summary>
    public bool IsNotableItem { get; set; }

    /// <summary>Gets or sets the optional event timestamp in UTC.</summary>
    public DateTimeOffset? TimestampUtc { get; set; }

    /// <summary>Gets or sets the item group.</summary>
    public int ItemGroup { get; set; }

    /// <summary>Gets or sets the item number.</summary>
    public int ItemNumber { get; set; }

    /// <summary>Gets or sets the English item name.</summary>
    public string ItemNameEn { get; set; } = string.Empty;

    /// <summary>Gets or sets the Vietnamese item name.</summary>
    public string ItemNameVi { get; set; } = string.Empty;

    /// <summary>Gets or sets the upgrade level (<c>0..15</c>).</summary>
    public int UpgradeLevel { get; set; }

    /// <summary>Gets or sets a value indicating whether the item has skill.</summary>
    public bool HasSkill { get; set; }

    /// <summary>Gets or sets a value indicating whether the item has luck.</summary>
    public bool HasLuck { get; set; }

    /// <summary>Gets or sets the additional option level.</summary>
    public int AdditionalOptionLevel { get; set; }

    /// <summary>Gets or sets the excellent options.</summary>
    public IReadOnlyList<string> ExcellentOptions { get; set; } = [];

    /// <summary>Gets or sets the ancient set name, or <see langword="null"/>.</summary>
    public string? AncientSetName { get; set; }

    /// <summary>Gets or sets the harmony option, or <see langword="null"/>.</summary>
    public string? HarmonyOption { get; set; }

    /// <summary>Gets or sets a value indicating whether the item has 380 Guardian option.</summary>
    public bool Has380Option { get; set; }

    /// <summary>Gets or sets the socket options.</summary>
    public IReadOnlyList<string> SocketOptions { get; set; } = [];

    /// <summary>Gets or sets the class requirement codes.</summary>
    public IReadOnlyList<string> ClassRequirements { get; set; } = [];
}

/// <summary>Query parameters for <see cref="PublicItemTrailWriter.Query"/>.</summary>
public sealed class PublicItemTrailQuery
{
    /// <summary>Gets or sets the realm key.</summary>
    public string? RealmKey { get; set; }

    /// <summary>Gets or sets the inclusive start date (UTC).</summary>
    public DateOnly? FromDate { get; set; }

    /// <summary>Gets or sets the inclusive end date (UTC).</summary>
    public DateOnly? ToDate { get; set; }

    /// <summary>Gets or sets the optional character substring filter (ignored when names are masked).</summary>
    public string? CharacterFilter { get; set; }

    /// <summary>Gets or sets the optional diacritic-insensitive item name query.</summary>
    public string? ItemQuery { get; set; }

    /// <summary>Gets or sets the optional event category filter or <c>"all"</c>.</summary>
    public string? EventType { get; set; }

    /// <summary>Gets or sets the 1-based page number.</summary>
    public int Page { get; set; } = 1;

    /// <summary>Gets or sets the page size (<c>1..100</c>).</summary>
    public int Limit { get; set; } = 25;
}

/// <summary>Internal query result returned by <see cref="PublicItemTrailWriter.Query"/>.</summary>
public sealed class PublicItemTrailQueryResult
{
    /// <summary>Gets or sets a value indicating whether character names are masked.</summary>
    public bool MaskedNames { get; set; }

    /// <summary>Gets or sets the 1-based page number.</summary>
    public int Page { get; set; } = 1;

    /// <summary>Gets or sets the page size.</summary>
    public int Limit { get; set; } = 25;

    /// <summary>Gets or sets the total matching entries.</summary>
    public int Total { get; set; }

    /// <summary>Gets or sets the page items.</summary>
    public List<PublicItemTrailEntryDto> Items { get; set; } = [];
}

/// <summary>JSON response DTO for <c>GET /portal/public/item-trail</c> (Obfuscar-safe).</summary>
public sealed class PublicItemTrailResponseDto
{
    /// <summary>Gets or sets the schema version.</summary>
    [JsonPropertyName("schemaVersion")]
    public int SchemaVersion { get; set; } = 1;

    /// <summary>Gets or sets the realm key.</summary>
    [JsonPropertyName("realm")]
    public string Realm { get; set; } = "s6";

    /// <summary>Gets or sets a value indicating whether character names are masked.</summary>
    [JsonPropertyName("maskedNames")]
    public bool MaskedNames { get; set; }

    /// <summary>Gets or sets the 1-based page number.</summary>
    [JsonPropertyName("page")]
    public int Page { get; set; } = 1;

    /// <summary>Gets or sets the page size.</summary>
    [JsonPropertyName("limit")]
    public int Limit { get; set; } = 25;

    /// <summary>Gets or sets the total matching entries.</summary>
    [JsonPropertyName("total")]
    public int Total { get; set; }

    /// <summary>Gets or sets the item trail entries.</summary>
    [JsonPropertyName("items")]
    public List<PublicItemTrailEntryDto> Items { get; set; } = [];
}

/// <summary>Single item trail entry DTO (Obfuscar-safe).</summary>
public sealed class PublicItemTrailEntryDto
{
    /// <summary>Gets or sets the UTC timestamp in ISO-8601 format.</summary>
    [JsonPropertyName("timestampUtc")]
    public string TimestampUtc { get; set; } = string.Empty;

    /// <summary>Gets or sets the event category.</summary>
    [JsonPropertyName("eventType")]
    public string EventType { get; set; } = string.Empty;

    /// <summary>Gets or sets the character name (masked if <c>maskCharacterNames == true</c>).</summary>
    [JsonPropertyName("characterName")]
    public string CharacterName { get; set; } = string.Empty;

    /// <summary>Gets or sets the source label.</summary>
    [JsonPropertyName("sourceLabel")]
    public string SourceLabel { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether the item carries <c>FunCloneTag</c>.</summary>
    [JsonPropertyName("isFunClone")]
    public bool IsFunClone { get; set; }

    /// <summary>Gets or sets the item summary.</summary>
    [JsonPropertyName("itemSummary")]
    public PublicItemTrailItemSummaryDto ItemSummary { get; set; } = new();
}

/// <summary>Item tooltip summary DTO for Public Item Trail (Obfuscar-safe).</summary>
public sealed class PublicItemTrailItemSummaryDto
{
    /// <summary>Gets or sets the item group.</summary>
    [JsonPropertyName("itemGroup")]
    public int ItemGroup { get; set; }

    /// <summary>Gets or sets the item number.</summary>
    [JsonPropertyName("itemNumber")]
    public int ItemNumber { get; set; }

    /// <summary>Gets or sets the localized EN/VI item name.</summary>
    [JsonPropertyName("itemName")]
    public InspectLocalizedTextDto ItemName { get; set; } = new();

    /// <summary>Gets or sets the upgrade level (<c>0..15</c>).</summary>
    [JsonPropertyName("upgradeLevel")]
    public int UpgradeLevel { get; set; }

    /// <summary>Gets or sets a value indicating whether the item has skill.</summary>
    [JsonPropertyName("hasSkill")]
    public bool HasSkill { get; set; }

    /// <summary>Gets or sets a value indicating whether the item has luck.</summary>
    [JsonPropertyName("hasLuck")]
    public bool HasLuck { get; set; }

    /// <summary>Gets or sets the additional option level.</summary>
    [JsonPropertyName("additionalOptionLevel")]
    public int AdditionalOptionLevel { get; set; }

    /// <summary>Gets or sets the excellent options.</summary>
    [JsonPropertyName("excellentOptions")]
    public List<string> ExcellentOptions { get; set; } = [];

    /// <summary>Gets or sets the ancient set name, or <see langword="null"/>.</summary>
    [JsonPropertyName("ancientSetName")]
    public string? AncientSetName { get; set; }

    /// <summary>Gets or sets the harmony option, or <see langword="null"/>.</summary>
    [JsonPropertyName("harmonyOption")]
    public string? HarmonyOption { get; set; }

    /// <summary>Gets or sets a value indicating whether the item has 380 Guardian option.</summary>
    [JsonPropertyName("has380Option")]
    public bool Has380Option { get; set; }

    /// <summary>Gets or sets the socket options.</summary>
    [JsonPropertyName("socketOptions")]
    public List<string> SocketOptions { get; set; } = [];

    /// <summary>Gets or sets the class requirement codes.</summary>
    [JsonPropertyName("classRequirements")]
    public List<string> ClassRequirements { get; set; } = [];
}
