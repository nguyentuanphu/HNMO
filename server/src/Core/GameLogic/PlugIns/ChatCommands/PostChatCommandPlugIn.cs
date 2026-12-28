// <copyright file="PostChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.PlayerActions.Chat;
using HNMO.GameLogic.Properties;
using HNMO.Interfaces;

/// <summary>Shows a message to all players, for a price.</summary>
/// <remarks>
/// Unconfirmed: the waiting time begins with a message which was shown.
/// Missing: the players of the other servers.
/// </remarks>
[Guid("ED2523C1-F66D-4B53-814E-D2FC0C1F46C0")]
[PlugIn]
[Display(Name = nameof(PlugInResources.PostChatCommandPlugIn_Name), Description = nameof(PlugInResources.PostChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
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
        if (await ChatPermission.TryPrepareMessageAsync(player, message).ConfigureAwait(false) is not { } filtered)
        {
            return;
        }

        var now = player.GameContext.Clock.UtcNow;
        if (this._lastTimes.TryGetValue(player, out var last) && last.Value.AddSeconds(settings.CooldownSeconds) - now is { Ticks: > 0 } rest)
        {
            player.ShowMessage(() => string.Format(CultureInfo.InvariantCulture, player.GetText("Wait {0} more seconds to /post.", "Chờ thêm {0} giây để /post."), Math.Ceiling(rest.TotalSeconds)));
            return;
        }

        if (settings.ZenCost > 0 && !player.TryRemoveMoney(settings.ZenCost))
        {
            player.ShowMessage(() => string.Format(CultureInfo.InvariantCulture, player.GetText("/post costs {0} zen.", "/post tốn {0} zen."), settings.ZenCost));
            return;
        }

        this._lastTimes.AddOrUpdate(player, new(now));
        (await player.GameContext.GetPlayersAsync().ConfigureAwait(false)).Where(x => x.SelectedCharacter is not null).ShowMessage(() => $"[POST] {player.Name}: {filtered}", MessageType.BlueNormal);
    }

    /// <inheritdoc />
    /// <remarks>Nothing happens.</remarks>
    protected override void RefuseEmpty(Player player)
    {
    }
}
