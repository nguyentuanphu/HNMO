// <copyright file="CreateMonsterChatCommand.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Combat;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;

/// <summary>Creates a monster near a game master.</summary>
[Guid("BF4DA282-8CFE-4110-B1C5-A01D3F224FAB")]
[PlugIn]
[Display(Name = nameof(PlugInResources.CreateMonsterChatCommand_Name), Description = nameof(PlugInResources.CreateMonsterChatCommand_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(CreateMonsterChatCommandArgs))]
public class CreateMonsterChatCommand : ChatCommandPlugInBase<CreateMonsterChatCommandArgs>
{
    private const string Command = "/createmonster";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.GameMaster;

    /// <inheritdoc />
    protected override ValueTask DoHandleCommandAsync(Player player, CreateMonsterChatCommandArgs arguments)
        => GameMasterMonsters.CreateAsync(player, arguments.MonsterNumber, 1, arguments.IsIntelligent ? null : _ => new PassiveIntelligence());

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
