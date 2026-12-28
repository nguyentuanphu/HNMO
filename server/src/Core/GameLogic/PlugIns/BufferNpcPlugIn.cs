// <copyright file="BufferNpcPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.NPC;

/// <summary>Grants configurable temporary buffs when talking to a buffer NPC such as Elf Soldier (#257).</summary>
[Guid("3e41f8b0-7d22-4c9e-a510-1b8a2c6d4e01")]
[PlugIn]
[Display(Name = nameof(PlugInResources.BufferNpcPlugIn_Name), Description = nameof(PlugInResources.BufferNpcPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class BufferNpcPlugIn : IFeaturePlugIn, IPlayerTalkToNpcPlugIn, ISupportCustomConfiguration<BufferNpcConfiguration>, ISupportDefaultCustomConfiguration, IDisabledByDefault
{
    /// <inheritdoc />
    public BufferNpcConfiguration? Configuration { get; set; }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new BufferNpcConfiguration();

    /// <inheritdoc />
    public async ValueTask PlayerTalksToNpcAsync(Player player, NonPlayerCharacter npc, NpcTalkEventArgs eventArgs)
    {
        if (eventArgs.HasBeenHandled)
        {
            return;
        }

        var settings = this.Configuration ??= new();
        if (!settings.NpcNumbers.Contains(npc.Definition.Number))
        {
            return;
        }

        if (player.Attributes is not { } attributes)
        {
            return;
        }

        eventArgs.HasBeenHandled = true;

        var level = (int)attributes[Stats.Level];
        if (settings.MaxLevel > 0 && level > settings.MaxLevel)
        {
            Tell(player, npc, player.GetText(
                $"Only characters up to level {settings.MaxLevel} may receive this buff.",
                $"Chỉ nhân vật tối đa cấp {settings.MaxLevel} mới có thể nhận hỗ trợ này."));
            return;
        }

        var resets = (int)attributes[Stats.Resets];
        if (settings.MaxResets >= 0 && resets > settings.MaxResets)
        {
            Tell(player, npc, player.GetText(
                $"Only characters up to {settings.MaxResets} resets may receive this buff.",
                $"Chỉ nhân vật tối đa {settings.MaxResets} lần reset mới có thể nhận hỗ trợ này."));
            return;
        }

        var effects = player.GameContext.Configuration.MagicEffects;
        var hasCustomDuration = settings.DurationSeconds > 0;
        var duration = hasCustomDuration ? TimeSpan.FromSeconds(settings.DurationSeconds) : TimeSpan.Zero;
        var pendingEffects = new List<MagicEffect>();

        foreach (var number in settings.BuffEffectNumbers.Distinct())
        {
            var definition = effects.FirstOrDefault(x => x.Number == number);
            if (definition is null)
            {
                continue;
            }

            var effect = hasCustomDuration
                ? player.CreateOwnEffect(definition, duration)
                : player.CreateOwnEffect(definition);
            if (effect is not null)
            {
                pendingEffects.Add(effect);
            }
        }

        if (pendingEffects.Count == 0)
        {
            Tell(player, npc, player.GetText(
                "No valid buffs are available right now.",
                "Hiện không có hiệu ứng hỗ trợ hợp lệ."));
            return;
        }

        var cost = Math.Max(0, settings.ZenCost);
        if (cost > 0 && !player.TryRemoveMoney(cost))
        {
            Tell(player, npc, player.GetText(
                $"You need {cost:N0} Zen for this buff.",
                $"Bạn cần {cost:N0} Zen để nhận hỗ trợ này."));
            return;
        }

        foreach (var effect in pendingEffects)
        {
            await player.MagicEffectList.AddEffectAsync(effect).ConfigureAwait(false);
        }

        Tell(player, npc, player.GetText(
            "You feel strengthened by the NPC's blessing!",
            "Bạn cảm thấy mạnh mẽ hơn nhờ phước lành hỗ trợ!"));
    }

    private static void Tell(Player player, NonPlayerCharacter npc, string text)
        => player.Show<IShowMessageOfObjectPlugIn>(x => x.ShowMessageOfObjectAsync(text, npc));
}
