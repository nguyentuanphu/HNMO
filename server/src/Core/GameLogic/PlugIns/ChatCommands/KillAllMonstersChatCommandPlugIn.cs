// <copyright file="KillAllMonstersChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;

/// <summary>Kills all monsters on the map of a game master.</summary>
/// <remarks>The game master counts as the killer. Summoned monsters, guards and traps stay.</remarks>
[Guid("EFFFEE34-BA59-49F1-A8A3-174CFACEA13C")]
[PlugIn]
[Display(Name = nameof(PlugInResources.KillAllMonstersChatCommandPlugIn_Name), Description = nameof(PlugInResources.KillAllMonstersChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(EmptyChatCommandArgs))]
public class KillAllMonstersChatCommandPlugIn : ChatCommandPlugInBase<EmptyChatCommandArgs>
{
    private const string Command = "/killall";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.GameMaster;

    /// <inheritdoc />
    protected override async ValueTask DoHandleCommandAsync(Player player, EmptyChatCommandArgs arguments)
    {
        var count = 0;
        foreach (var monster in player.CurrentMap?.GetObjects().OfType<Monster>().Where(x => x is { IsAlive: true, SummonedBy: null } && x.Definition.ObjectKind == NpcObjectKind.Monster) ?? [])
        {
            await monster.TakeHitAsync(new(new((uint)monster.CurrentHealth, 0, 0)), player).ConfigureAwait(false);
            count++;
        }

        Show(player, () => PlayerMessage.KillAllMonstersFormat, count);
    }
}
