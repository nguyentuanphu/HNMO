// <copyright file="QuestMonsterKillCountPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions.Quests;
using HNMO.GameLogic.Properties;

/// <summary>Counts the monsters which a player kills for its quests.</summary>
[Guid("416C2231-D7FE-414A-9321-26622E262EF5")]
[PlugIn]
[Display(Name = nameof(PlugInResources.QuestMonsterKillCountPlugIn_Name), Description = nameof(PlugInResources.QuestMonsterKillCountPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class QuestMonsterKillCountPlugIn : IAttackableGotKilledPlugIn, ISupportCustomConfiguration<QuestMonsterKillCountPlugInConfiguration>, ISupportDefaultCustomConfiguration
{
    /// <inheritdoc />
    public QuestMonsterKillCountPlugInConfiguration? Configuration { get; set; } = new();

    /// <inheritdoc />
    public object CreateDefaultConfig() => new QuestMonsterKillCountPlugInConfiguration();

    /// <inheritdoc />
    /// <remarks>
    /// Unconfirmed: it only counts for the one who kills, also by a pet or a summoned monster, and not for the party. After the last
    /// needed one nothing is shown any more.
    /// </remarks>
    public ValueTask AttackableGotKilledAsync(IAttackable killed, ICombatant killer)
        => killed is AttackableNpcBase monster && (killer as Player ?? killer.Owner as Player) is { } player
            ? player.ChangeStoredDataAsync(() => this.Count(player, monster), () => default)
            : default;

    private void Count(Player player, AttackableNpcBase monster)
    {
        foreach (var state in player.SelectedCharacter?.QuestStates ?? [])
        {
            foreach (var requirement in state.ActiveQuest?.RequiredMonsterKills.Where(x => x.Monster == monster.Definition && state.GetKills(x) < x.MinimumNumber).ToList() ?? [])
            {
                if (state.RequirementStates.FirstOrDefault(x => x.Requirement == requirement) is not { } progress)
                {
                    progress = player.PersistenceContext.CreateNew<QuestMonsterKillRequirementState>();
                    progress.Requirement = requirement;
                    state.RequirementStates.Add(progress);
                }

                progress.KillCount++;
                var format = this.Configuration?.Message ?? new QuestMonsterKillCountPlugInConfiguration().Message;
                player.ShowMessage(() => string.Format(CultureInfo.InvariantCulture, format, state.ActiveQuest!.Name, monster.Definition.Designation, progress.KillCount, requirement.MinimumNumber));
            }
        }
    }
}
