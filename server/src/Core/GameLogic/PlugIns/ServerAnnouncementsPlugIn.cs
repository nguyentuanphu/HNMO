// <copyright file="ServerAnnouncementsPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Shows messages to all players in the world, one after the other.</summary>
/// <remarks>Each time one message comes, the first one at once.</remarks>
[Guid("2D6C9E4A-7B3E-4F8C-9E1D-8A4B6F0C2E7D")]
[PlugIn]
[Display(Name = nameof(PlugInResources.ServerAnnouncementsPlugIn_Name), Description = nameof(PlugInResources.ServerAnnouncementsPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class ServerAnnouncementsPlugIn : IPeriodicTaskPlugIn, ISupportCustomConfiguration<ServerAnnouncementsConfiguration>, ISupportDefaultCustomConfiguration, IDisabledByDefault
{
    private static readonly TimeSpan MinimumInterval = TimeSpan.FromSeconds(10);
    private readonly ConditionalWeakTable<GameContext, Turn> _turns = [];
    private int _forcedMessages;

    /// <inheritdoc />
    public ServerAnnouncementsConfiguration? Configuration { get; set; }

    /// <inheritdoc />
    public object CreateDefaultConfig() => ServerAnnouncementsConfiguration.CreateDefault();

    /// <inheritdoc />
    public async ValueTask ExecuteTaskAsync(GameContext gameContext)
    {
        var settings = this.Configuration ??= ServerAnnouncementsConfiguration.CreateDefault();
        var now = gameContext.Clock.UtcNow;
        var turn = this._turns.GetValue(gameContext, _ => new());
        var interval = settings.Interval < MinimumInterval ? MinimumInterval : settings.Interval;
        if (Interlocked.Exchange(ref this._forcedMessages, 0) == 0 && now - turn.Last < interval)
        {
            return;
        }

        turn.Last = now;
        List<Announcement> messages = [.. settings.Messages.Where(x => !string.IsNullOrWhiteSpace(x.Text.Value))];
        if (messages.Count == 0)
        {
            return;
        }

        var message = messages[turn.Next % messages.Count];
        turn.Next = (turn.Next + 1) % messages.Count;
        (await gameContext.GetPlayersAsync().ConfigureAwait(false)).Where(x => x.SelectedCharacter is not null).ShowMessage(() => message.Text.ToString() ?? string.Empty, message.Type);
    }

    /// <inheritdoc />
    public void ForceStart() => Interlocked.Increment(ref this._forcedMessages);

    private sealed class Turn
    {
        public DateTime Last { get; set; } = DateTime.MinValue;

        public int Next { get; set; }
    }
}
