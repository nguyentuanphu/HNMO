// <copyright file="OfflineWhispersPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views;

/// <summary>Keeps whispers sent to offline characters and delivers them upon login.</summary>
[Guid("d3a7c915-6e2b-4f80-9b4d-2a61e8c07f53")]
[PlugIn]
[Display(Name = nameof(PlugInResources.OfflineWhispersPlugIn_Name), Description = nameof(PlugInResources.OfflineWhispersPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class OfflineWhispersPlugIn : IFeaturePlugIn, IPlayerStateChangedPlugIn, ISupportCustomConfiguration<OfflineWhispersConfiguration>, ISupportDefaultCustomConfiguration
{
    private readonly Lock _sync = new();
    private Dictionary<string, List<StoredWhisper>> _queues = new(StringComparer.OrdinalIgnoreCase);
    private string? _loadedPath;
    private bool _loadFailed;

    /// <inheritdoc />
    public OfflineWhispersConfiguration? Configuration { get; set; }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new OfflineWhispersConfiguration();

    /// <inheritdoc />
    public ValueTask PlayerStateChangedAsync(Player player, State previousState, State currentState)
    {
        if (previousState != PlayerState.CharacterSelection
            || currentState != PlayerState.EnteredWorld
            || player.SelectedCharacter is not { Name: { } name })
        {
            return default;
        }

        List<StoredWhisper> pending;
        var key = name.Trim();
        var now = player.GameContext.Clock.UtcNow;
        var settings = this.Configuration ??= new();
        var cutoff = now - TimeSpan.FromDays(Math.Clamp(settings.MaximumAgeDays, 1, 90));

        lock (this._sync)
        {
            this.EnsureLoadedLocked(settings.FileName);
            this.PruneExpiredLocked(cutoff);
            if (!this._queues.TryGetValue(key, out var queued) || queued.Count == 0)
            {
                return default;
            }

            pending = [.. queued];
        }

        var deliveredCount = 0;
        foreach (var entry in pending)
        {
            var text = $"{PlayerMessage.OfflineWhisperPrefix} {entry.Message}";
            player.Show<IChatViewPlugIn>(x => x.ChatMessageAsync(text, entry.SenderName, ChatMessageType.Whisper));
            deliveredCount++;
        }

        lock (this._sync)
        {
            if (this._queues.TryGetValue(key, out var current) && deliveredCount > 0)
            {
                var toRemove = Math.Min(deliveredCount, current.Count);
                current.RemoveRange(0, toRemove);
                if (current.Count == 0)
                {
                    this._queues.Remove(key);
                }

                this.SaveLocked(settings.FileName);
            }
        }

        return default;
    }

    /// <summary>Attempts to store a whisper for an offline character.</summary>
    /// <param name="sender">The sending player.</param>
    /// <param name="receiverName">The target character name.</param>
    /// <param name="message">The whisper message.</param>
    /// <returns><c>true</c> if handled (stored or rejected as full).</returns>
    public bool TryStore(Player sender, string receiverName, string message)
    {
        if (string.IsNullOrWhiteSpace(receiverName))
        {
            return false;
        }

        var settings = this.Configuration ??= new();
        var maxPerReceiver = Math.Clamp(settings.MaximumPerReceiver, 1, 200);
        var maxAge = TimeSpan.FromDays(Math.Clamp(settings.MaximumAgeDays, 1, 90));
        var now = sender.GameContext.Clock.UtcNow;
        var cutoff = now - maxAge;
        var key = receiverName.Trim();

        lock (this._sync)
        {
            this.EnsureLoadedLocked(settings.FileName);
            this.PruneExpiredLocked(cutoff);

            if (!this._queues.TryGetValue(key, out var list))
            {
                list = [];
                this._queues[key] = list;
            }

            if (list.Count >= maxPerReceiver)
            {
                sender.ShowMessage(() => string.Format(PlayerMessage.Culture, PlayerMessage.OfflineWhisperReceiverFull, receiverName));
                return true;
            }

            list.Add(new(sender.Name, message, now));
            this.SaveLocked(settings.FileName);
        }

        sender.ShowMessage(() => string.Format(PlayerMessage.Culture, PlayerMessage.OfflineWhisperStored, receiverName));
        return true;
    }

    private static string? ResolvePath(string? fileName)
        => string.IsNullOrWhiteSpace(fileName)
            ? null
            : Path.IsPathRooted(fileName)
                ? Path.GetFullPath(fileName)
                : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, fileName));

    private void EnsureLoadedLocked(string? fileName)
    {
        var path = ResolvePath(fileName);
        if (string.Equals(this._loadedPath, path, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        this._loadedPath = path;
        if (path is null || !File.Exists(path))
        {
            return;
        }

        try
        {
            var json = File.ReadAllText(path);
            var loaded = JsonSerializer.Deserialize<Dictionary<string, List<StoredWhisper>>>(json);
            if (loaded is not null)
            {
                this._queues = new(loaded, StringComparer.OrdinalIgnoreCase);
            }

            this._loadFailed = false;
        }
        catch (JsonException)
        {
            this._loadFailed = true;
            this._queues = new(StringComparer.OrdinalIgnoreCase);
            try
            {
                var stamp = DateTimeOffset.UtcNow.ToString("yyyyMMddHHmmssfff", System.Globalization.CultureInfo.InvariantCulture);
                File.Move(path, $"{path}.corrupt-{stamp}.bak", overwrite: false);
                this._loadFailed = false;
            }
            catch (Exception moveEx) when (moveEx is IOException or UnauthorizedAccessException)
            {
                // Leave file untouched and block SaveLocked from overwriting it with empty data.
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Keep existing file untouched and refuse to overwrite it with empty data.
            this._loadFailed = true;
            this._queues = new(StringComparer.OrdinalIgnoreCase);
        }
    }

    private void PruneExpiredLocked(DateTime cutoffUtc)
    {
        List<string>? empty = null;
        foreach (var pair in this._queues)
        {
            pair.Value.RemoveAll(x => x.SentAtUtc < cutoffUtc);
            if (pair.Value.Count == 0)
            {
                empty ??= [];
                empty.Add(pair.Key);
            }
        }

        if (empty is not null)
        {
            foreach (var key in empty)
            {
                this._queues.Remove(key);
            }
        }
    }

    private void SaveLocked(string? fileName)
    {
        if (this._loadFailed)
        {
            return;
        }

        var path = ResolvePath(fileName);
        if (path is null)
        {
            return;
        }

        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var tempPath = $"{path}.{Guid.NewGuid():N}.tmp";
        File.WriteAllText(tempPath, JsonSerializer.Serialize(this._queues));
        File.Move(tempPath, path, overwrite: true);
    }

    private sealed record StoredWhisper(string SenderName, string Message, DateTime SentAtUtc);
}
