// <copyright file="PostChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.Chat;
using HNMO.GameLogic.Properties;
using HNMO.Interfaces;

/// <summary>Shows a message to all players, for a price.</summary>
/// <remarks>
/// Unconfirmed: the master level doesn't count for the level, and the waiting time begins with a message which was shown.
/// Missing: the players of the other servers.
/// </remarks>
[Guid("ED2523C1-F66D-4B53-814E-D2FC0C1F46C0")]
[PlugIn]
[ChatCommandHelp(Command)]
public class PostChatCommandPlugIn : MessageChatCommandPlugInBase, ISupportCustomConfiguration<PostChatCommandConfiguration>, ISupportDefaultCustomConfiguration
{
    private const string Command = "/post";

    private readonly ConditionalWeakTable<Player, StrongBox<DateTime>> _lastTimes = [];

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public PostChatCommandConfiguration? Configuration { get; set; }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new PostChatCommandConfiguration();

    /// <inheritdoc />
    protected override async ValueTask HandleMessageAsync(Player player, string message)
    {
        var settings = this.Configuration ??= new();
        if (!await ChatPermission.MayChatAsync(player, message).ConfigureAwait(false) || player.Attributes is not { } attributes)
        {
            return;
        }

        if (attributes[Stats.Level] < settings.MinimumLevel)
        {
            player.ShowMessage(() => string.Format(CultureInfo.InvariantCulture, player.GetText("You need at least level {0} for this command.", "Bạn cần ít nhất cấp {0} để dùng lệnh này."), settings.MinimumLevel));
            return;
        }

        var now = player.GameContext.Clock.UtcNow;
        if (this._lastTimes.TryGetValue(player, out var last) && last.Value.AddSeconds(settings.CooldownSeconds) - now is { Ticks: > 0 } rest)
        {
            player.ShowMessage(() => string.Format(CultureInfo.InvariantCulture, player.GetText("Please wait {0} seconds before your next message.", "Vui lòng chờ {0} giây trước khi gửi tin tiếp theo."), Math.Ceiling(rest.TotalSeconds)));
            return;
        }

        if (!player.TryRemoveMoney(Math.Max(0, settings.RequiredZen)))
        {
            player.ShowMessage(() => PlayerMessage.NotEnoughMoneyToProceed);
            return;
        }

        this._lastTimes.AddOrUpdate(player, new(now));
        (await player.GameContext.GetPlayersAsync().ConfigureAwait(false)).Where(x => x.SelectedCharacter is not null).ShowMessage(() => $"{settings.Prefix} {player.Name}: {message}", MessageType.BlueNormal);
    }
}
