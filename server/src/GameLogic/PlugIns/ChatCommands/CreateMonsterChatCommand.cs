// <copyright file="CreateMonsterChatCommand.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.Runtime.InteropServices;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.PlugIns;

/// <summary>
/// A chat command to create a new monster which can be remote controlled.
/// </summary>
[Guid("BF4DA282-8CFE-4110-B1C5-A01D3F224FAB")]
[PlugIn]
[Display(Name = nameof(PlugInResources.CreateMonsterChatCommand_Name), Description = nameof(PlugInResources.CreateMonsterChatCommand_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(CreateMonsterChatCommandArgs), CharacterStatus.GameMaster)]
internal class CreateMonsterChatCommand : ChatCommandPlugInBase<CreateMonsterChatCommandArgs>
{
    private const string Command = "/createmonster";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc/>
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.GameMaster;

    /// <inheritdoc />
    protected override async ValueTask DoHandleCommandAsync(Player gameMaster, CreateMonsterChatCommandArgs arguments)
    {
        var monsterDef = gameMaster.GameContext.Configuration.Monsters.FirstOrDefault(m => m.Number == arguments.MonsterNumber);
        if (monsterDef is null)
        {
            await gameMaster.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.MonsterNotFoundByNumber), arguments.MonsterNumber).ConfigureAwait(false);
            return;
        }

        var gameMap = gameMaster.CurrentMap;
        var area = new MonsterSpawnArea
        {
            GameMap = gameMap!.Definition,
            MonsterDefinition = monsterDef,
            SpawnTrigger = SpawnTrigger.OnceAtEventStart,
            Quantity = 1,
            X1 = (byte)Math.Max(gameMaster.Position.X - 3, byte.MinValue),
            X2 = (byte)Math.Min(gameMaster.Position.X + 3, byte.MaxValue),
            Y1 = (byte)Math.Max(gameMaster.Position.Y - 3, byte.MinValue),
            Y2 = (byte)Math.Min(gameMaster.Position.Y + 3, byte.MaxValue),
        };

        INpcIntelligence intelligence = arguments.IsIntelligent ? new BasicMonsterIntelligence() : new NullMonsterIntelligence();
        var monster = new Monster(area, monsterDef, gameMap, gameMaster.GameContext.DropGenerator, intelligence, gameMaster.GameContext.PlugInManager, gameMaster.GameContext.PathFinderPool);
        intelligence.Npc = monster;

        try
        {
            monster.Initialize();
        }
        catch (InvalidOperationException)
        {
            var isVi = string.Equals(gameMaster.Culture.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase);
            await gameMaster.ShowBlueMessageAsync(
                isVi ? "Không tìm thấy điểm xuất hiện quái hợp lệ gần vị trí của bạn." : "No valid spawn point found near your position.").ConfigureAwait(false);
            return;
        }

        await gameMap.AddAsync(monster).ConfigureAwait(false);
        monster.OnSpawn();

        await gameMaster.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.MonsterCreatedByGameMaster), arguments.MonsterNumber, monster.Id).ConfigureAwait(false);
    }
}