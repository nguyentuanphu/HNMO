// <copyright file="CreateMonsterChatCommand.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Combat;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;

/// <summary>Creates a monster which a game master can move.</summary>
/// <remarks>Unconfirmed: it doesn't come back after its death, and gives no experience and no items.</remarks>
[Guid("BF4DA282-8CFE-4110-B1C5-A01D3F224FAB")]
[PlugIn]
[ChatCommandHelp(Command, typeof(CreateMonsterChatCommandArgs))]
public class CreateMonsterChatCommand : ChatCommandPlugInBase<CreateMonsterChatCommandArgs>
{
    private const string Command = "/createmonster";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.GameMaster;

    /// <inheritdoc />
    protected override async ValueTask DoHandleCommandAsync(Player player, CreateMonsterChatCommandArgs arguments)
    {
        if (player.CurrentMap is not { } map || GameMasterMonsters.FindKind(player, arguments.MonsterNumber) is not { } definition)
        {
            return;
        }

        var context = player.GameContext;
        var area = GameMasterMonsters.MakeArea(player, map, definition, 1);
        var monster = new Monster(area, definition, map, context.Realm, arguments.IsIntelligent ? null : _ => new PassiveIntelligence(), context.Clock);
        GameMasterMonsters.MakeMovable(monster);
        await monster.SpawnAsync().ConfigureAwait(false);
        Show(player, () => PlayerMessage.MonsterCreatedByGameMaster, definition.Number, monster.Id);
    }

    /// <summary>Does nothing by itself.</summary>
    private sealed class PassiveIntelligence : INpcIntelligence
    {
        /// <inheritdoc />
        public ValueTask<TimeSpan> ActAsync() => new(TimeSpan.FromMinutes(1));

        /// <inheritdoc />
        public void RegisterHit(ICombatant attacker)
        {
        }

        /// <inheritdoc />
        public void Forget()
        {
        }
    }
}
