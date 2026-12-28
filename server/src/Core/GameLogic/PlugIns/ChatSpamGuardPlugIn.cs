// <copyright file="ChatSpamGuardPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Properties;

/// <summary>Drops chat lines of a player who repeats the same text too often or writes too many lines in a short time.</summary>
[Guid("a6f03d2b-91c4-4e7a-b85f-0c3e7d14a962")]
[PlugIn]
[Display(Name = nameof(PlugInResources.ChatSpamGuardPlugIn_Name), Description = nameof(PlugInResources.ChatSpamGuardPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class ChatSpamGuardPlugIn : IFeaturePlugIn, ISupportCustomConfiguration<ChatSpamGuardConfiguration>, ISupportDefaultCustomConfiguration
{
    private readonly ConditionalWeakTable<Player, PlayerHistory> _histories = [];

    /// <inheritdoc />
    public ChatSpamGuardConfiguration? Configuration { get; set; }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new ChatSpamGuardConfiguration();

    /// <summary>Checks whether <paramref name="sender"/> may send <paramref name="message"/> now.</summary>
    /// <param name="sender">The sending player.</param>
    /// <param name="message">The chat message.</param>
    /// <returns><c>true</c> if allowed; <c>false</c> if dropped as spam.</returns>
    internal bool TryAllow(Player sender, string message)
    {
        if (sender.SelectedCharacter?.CharacterStatus >= CharacterStatus.GameMaster)
        {
            return true;
        }

        var settings = this.Configuration ??= new();
        var maxRepeats = Math.Clamp(settings.MaximumRepeats, 0, 100);
        var maxLines = Math.Clamp(settings.MaximumLines, 0, 100);
        if (maxRepeats == 0 && maxLines == 0)
        {
            return true;
        }

        var now = sender.GameContext.Clock.UtcNow;
        var repeatWindow = TimeSpan.FromSeconds(Math.Clamp(settings.RepeatSeconds, 1, 3600));
        var lineWindow = TimeSpan.FromSeconds(Math.Clamp(settings.LineSeconds, 1, 3600));
        var retainFrom = now - (repeatWindow > lineWindow ? repeatWindow : lineWindow);
        var normalized = message.Trim();
        var history = this._histories.GetValue(sender, static _ => new());

        lock (history.Sync)
        {
            history.Entries.RemoveAll(x => x.Timestamp < retainFrom);

            if (maxLines > 0)
            {
                var lineCutoff = now - lineWindow;
                var lineCount = history.Entries.Count(x => x.Timestamp >= lineCutoff);
                if (lineCount >= maxLines)
                {
                    sender.ShowMessage(() => PlayerMessage.ChatSpamWarning);
                    return false;
                }
            }

            if (maxRepeats > 0)
            {
                var repeatCutoff = now - repeatWindow;
                var repeatCount = history.Entries.Count(x =>
                    x.Timestamp >= repeatCutoff && string.Equals(x.Text, normalized, StringComparison.OrdinalIgnoreCase));
                if (repeatCount >= maxRepeats)
                {
                    sender.ShowMessage(() => PlayerMessage.ChatSpamWarning);
                    return false;
                }
            }

            history.Entries.Add((normalized, now));
            return true;
        }
    }

    private sealed class PlayerHistory
    {
        public Lock Sync { get; } = new();

        public List<(string Text, DateTime Timestamp)> Entries { get; } = [];
    }
}
