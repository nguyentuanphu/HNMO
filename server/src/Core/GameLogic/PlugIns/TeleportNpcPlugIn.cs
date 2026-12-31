// <copyright file="TeleportNpcPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using System.Text.Json;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.NPC;

/// <summary>Opens a configurable teleport destination dialog for configured NPCs and performs verified warps.</summary>
[Guid("a8f3e190-2c4b-4d7e-9a61-3d5c7e8f1a24")]
[PlugIn]
[Display(Name = nameof(PlugInResources.TeleportNpcPlugIn_Name), Description = nameof(PlugInResources.TeleportNpcPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class TeleportNpcPlugIn : IFeaturePlugIn, IPlayerTalkToNpcPlugIn, ISupportCustomConfiguration<TeleportNpcConfiguration>, ISupportDefaultCustomConfiguration, IDisabledByDefault
{
    /// <inheritdoc />
    public TeleportNpcConfiguration? Configuration { get; set; }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new TeleportNpcConfiguration();

    /// <inheritdoc />
    public async ValueTask PlayerTalksToNpcAsync(Player player, NonPlayerCharacter npc, NpcTalkEventArgs eventArgs)
    {
        if (eventArgs.HasBeenHandled)
        {
            return;
        }

        var settings = this.Configuration ??= new();
        if (!settings.Enabled || !settings.NpcNumbers.Contains(npc.Definition.Number))
        {
            return;
        }

        eventArgs.HasBeenHandled = true;
        await this.SendStateAsync(player, requested: true).ConfigureAwait(false);
    }

    /// <summary>Handles an inbound <c>HnmoTeleportNpcCommand</c> packet.</summary>
    /// <param name="player">The player.</param>
    /// <param name="action">Command action byte (0 = request state, 1 = warp).</param>
    /// <param name="destinationId">The selected destination id.</param>
    /// <returns>The task.</returns>
    public async ValueTask HandleCommandAsync(Player player, byte action, string? destinationId)
    {
        if (action == 1 && !string.IsNullOrWhiteSpace(destinationId))
        {
            await this.WarpAsync(player, destinationId).ConfigureAwait(false);
            return;
        }

        await this.SendStateAsync(player, requested: true).ConfigureAwait(false);
    }

    /// <summary>Attempts to warp <paramref name="player"/> to the configured destination <paramref name="destinationId"/>.</summary>
    /// <param name="player">The player.</param>
    /// <param name="destinationId">The destination id.</param>
    /// <returns>Outcome flag and localized message.</returns>
    public async ValueTask<(bool Success, string Message)> WarpAsync(Player player, string destinationId)
    {
        var settings = this.Configuration ??= new();
        if (!settings.Enabled)
        {
            return await FailAsync(player.GetText("Teleport NPC feature is disabled.", "Dịch chuyển NPC đang tắt.")).ConfigureAwait(false);
        }

        if (player.SelectedCharacter is null || player.Attributes is not { } attributes)
        {
            return await FailAsync(PlayerMessage.NotEnteredTheGame).ConfigureAwait(false);
        }

        if (await player.GameContext.Restrictions.RefuseInRealmAsync(player, RestrictedAction.Warp).ConfigureAwait(false))
        {
            return (false, string.Empty);
        }

        var dest = settings.Destinations.FirstOrDefault(x => x.Enabled && string.Equals(x.Id, destinationId.Trim(), StringComparison.OrdinalIgnoreCase));
        if (dest is null)
        {
            return await FailAsync(player.GetText("Destination not found.", "Không tìm thấy điểm dịch chuyển.")).ConfigureAwait(false);
        }

        var level = (int)attributes[Stats.Level];
        if (dest.MinLevel > 0 && level < dest.MinLevel)
        {
            return await FailAsync(player.GetText(
                $"You need at least level {dest.MinLevel} to warp here.",
                $"Bạn cần ít nhất cấp {dest.MinLevel} để dịch chuyển tới đây.")).ConfigureAwait(false);
        }

        if (dest.MaxLevel > 0 && level > dest.MaxLevel)
        {
            return await FailAsync(player.GetText(
                $"Maximum allowed level for this warp is {dest.MaxLevel}.",
                $"Cấp tối đa để dịch chuyển tới đây là {dest.MaxLevel}.")).ConfigureAwait(false);
        }

        var resets = (int)attributes[Stats.Resets];
        if (dest.MinResets > 0 && resets < dest.MinResets)
        {
            return await FailAsync(player.GetText(
                $"You need at least {dest.MinResets} resets to warp here.",
                $"Bạn cần ít nhất {dest.MinResets} lần reset để dịch chuyển tới đây.")).ConfigureAwait(false);
        }

        if (dest.VipOnly && attributes[Stats.IsVip] <= 0)
        {
            return await FailAsync(player.GetText("This destination requires VIP status.", "Điểm đến này chỉ dành cho VIP.")).ConfigureAwait(false);
        }

        if (!dest.AllowPk && player.IsOutlaw)
        {
            return await FailAsync(player.GetText("Outlaws cannot warp to this destination.", "Sát thủ không thể dịch chuyển tới điểm này.")).ConfigureAwait(false);
        }

        var targetMap = player.GameContext.Configuration.Maps.FirstOrDefault(x => x.Number == dest.MapNumber && x.Discriminator == 0)
            ?? player.GameContext.Configuration.Maps.FirstOrDefault(x => x.Number == dest.MapNumber);
        if (targetMap is null)
        {
            return await FailAsync(player.GetText("Target map is not available.", "Bản đồ đích không khả dụng.")).ConfigureAwait(false);
        }

        if (player.GameContext.WarpRules.GetRefusal(player, targetMap) is { } refusal)
        {
            return await FailAsync(refusal).ConfigureAwait(false);
        }

        var cost = Math.Max(0, dest.ZenCost);
        if (cost > 0 && !player.TryRemoveMoney(cost))
        {
            return await FailAsync(player.GetText($"You need {cost:N0} Zen to warp.", $"Bạn cần {cost:N0} Zen để dịch chuyển.")).ConfigureAwait(false);
        }

        var gate = new ExitGate
        {
            Map = targetMap,
            X1 = dest.TargetX,
            X2 = dest.TargetX,
            Y1 = dest.TargetY,
            Y2 = dest.TargetY,
        };

        var openedNpcBeforeWarp = player.OpenedNpc;
        if (!await player.WarpToAsync(gate).ConfigureAwait(false))
        {
            if (cost > 0)
            {
                player.TryRemoveMoney(-cost);
            }

            return await FailAsync(player.GetText("Could not warp to target coordinates.", "Không thể dịch chuyển tới tọa độ đích.")).ConfigureAwait(false);
        }

        if (settings.CloseAfterWarp)
        {
            if (player.OpenedNpc is not null)
            {
                var closed = await player.RunPersistenceExclusiveAsync(() => CloseNpcDialogAction.CloseAsync(player)).ConfigureAwait(false);
                if (closed is not null)
                {
                    player.Show<INpcDialogClosedPlugIn>(x => x.DialogClosedAsync(closed.Definition));
                }
            }
            else if (openedNpcBeforeWarp is not null && player.PlayerState.CurrentState == PlayerState.NpcDialogOpened)
            {
                await player.PlayerState.TryAdvanceFromAsync([PlayerState.NpcDialogOpened], PlayerState.EnteredWorld).ConfigureAwait(false);
            }
        }

        var ok = player.GetText(
            $"Warped to {dest.NameEn}.",
            $"Đã dịch chuyển tới {dest.NameVi}.");
        await this.SendStateAsync(player, requested: true, success: true, ok).ConfigureAwait(false);
        return (true, ok);

        async ValueTask<(bool, string)> FailAsync(string reason)
        {
            player.ShowMessage(() => reason);
            await this.SendStateAsync(player, requested: true, success: false, reason).ConfigureAwait(false);
            return (false, reason);
        }
    }

    /// <summary>Pushes destination state JSON to <see cref="IHnmoTeleportNpcViewPlugIn"/>.</summary>
    /// <param name="player">The player.</param>
    /// <param name="requested">Whether requested explicitly.</param>
    /// <param name="success">Outcome flag.</param>
    /// <param name="message">Optional status message.</param>
    /// <returns>The task.</returns>
    public ValueTask SendStateAsync(Player player, bool requested = true, bool success = true, string? message = null)
        => player.InvokeViewPlugInAsync<IHnmoTeleportNpcViewPlugIn>(x => x.ShowTeleportNpcStateAsync(this.BuildStateJson(player, success, message), requested));

    /// <summary>Serializes the teleport NPC UI payload matching <c>TeleportNpcStatePayload</c>.</summary>
    /// <param name="player">The player.</param>
    /// <param name="success">Outcome flag.</param>
    /// <param name="message">Optional message.</param>
    /// <returns>Serialized JSON string.</returns>
    public string BuildStateJson(Player player, bool success = true, string? message = null)
    {
        var settings = this.Configuration ??= new();
        var level = (int)(player.Attributes?[Stats.Level] ?? 1);
        var resets = (int)(player.Attributes?[Stats.Resets] ?? 0);
        var vipLevel = (int)(player.Attributes?[Stats.IsVip] ?? 0);
        var zen = player.Money;
        var isPk = player.IsOutlaw;

        var items = settings.Destinations.Where(d => d.Enabled).Select(d =>
        {
            var reasonEn = string.Empty;
            var reasonVi = string.Empty;
            if (d.MinLevel > 0 && level < d.MinLevel)
            {
                reasonEn = $"Requires level {d.MinLevel}.";
                reasonVi = $"Cần cấp {d.MinLevel}.";
            }
            else if (d.MaxLevel > 0 && level > d.MaxLevel)
            {
                reasonEn = $"Max level {d.MaxLevel}.";
                reasonVi = $"Cấp tối đa {d.MaxLevel}.";
            }
            else if (d.MinResets > 0 && resets < d.MinResets)
            {
                reasonEn = $"Requires {d.MinResets} resets.";
                reasonVi = $"Cần {d.MinResets} reset.";
            }
            else if (d.VipOnly && vipLevel <= 0)
            {
                reasonEn = "Requires VIP.";
                reasonVi = "Yêu cầu VIP.";
            }
            else if (!d.AllowPk && isPk)
            {
                reasonEn = "PK blocked.";
                reasonVi = "Cấm sát thủ.";
            }
            else if (d.ZenCost > 0 && zen < d.ZenCost)
            {
                reasonEn = $"Requires {d.ZenCost:N0} Zen.";
                reasonVi = $"Cần {d.ZenCost:N0} Zen.";
            }

            return new
            {
                id = d.Id,
                nameEn = d.NameEn,
                nameVi = d.NameVi,
                mapNumber = d.MapNumber,
                targetX = d.TargetX,
                targetY = d.TargetY,
                minLevel = d.MinLevel,
                maxLevel = d.MaxLevel,
                minResets = d.MinResets,
                zenCost = d.ZenCost,
                vipOnly = d.VipOnly,
                allowPk = d.AllowPk,
                eligible = string.IsNullOrEmpty(reasonEn),
                reasonEn,
                reasonVi,
            };
        });

        return JsonSerializer.Serialize(new
        {
            v = 1,
            enabled = settings.Enabled,
            open = true,
            closeAfterWarp = settings.CloseAfterWarp,
            me = new
            {
                level,
                resets,
                vipLevel,
                zen,
                isPk,
            },
            destinations = items,
            @event = string.IsNullOrEmpty(message) ? null : new { ok = success, textEn = message, textVi = message },
        });
    }
}
