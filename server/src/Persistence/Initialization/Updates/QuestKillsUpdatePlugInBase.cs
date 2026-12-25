// <copyright file="QuestKillsUpdatePlugInBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using HNMO.DataModel.Configuration;
using HNMO.Interfaces;
using HNMO.Persistence.Initialization.Properties;

/// <summary>
/// Corrects which and how many monsters four kinds of quests of the group 18 ask for, in existing databases.
/// </summary>
/// <remarks>
/// A requirement is only changed when it's still the one which HNMO created, so one which the host changed is kept. It's changed
/// in place, so the kills which a character has already for a quest in progress stay.
/// </remarks>
public abstract class QuestKillsUpdatePlugInBase : UpdatePlugInBase
{
    private const short QuestGroup = 18;

    /// <summary>Gets the changed requirements: the quest number, and the monster and count before and now.</summary>
    internal static IReadOnlyList<(short Quest, short OldMonster, int OldCount, short Monster, int Count)> Changes { get; } =
    [
        (7, 419, 15, 421, 15),
        (37, 9, 50, 17, 50),
        (56, 18, 50, 18, 15),
        (57, 8, 15, 8, 50),
    ];

    /// <inheritdoc />
    public override string Name => PlugInResources.QuestKillsUpdatePlugIn_Name;

    /// <inheritdoc />
    public override string Description => PlugInResources.QuestKillsUpdatePlugIn_Description;

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 25, 2, 0, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        foreach (var (number, oldMonster, oldCount, newMonster, newCount) in Changes)
        {
            if (gameConfiguration.Monsters.FirstOrDefault(m => m.Number == newMonster) is not { } monster)
            {
                continue;
            }

            foreach (var quest in gameConfiguration.Monsters.SelectMany(m => m.Quests).Where(q => q.Group == QuestGroup && q.Number == number).Distinct())
            {
                if (quest.RequiredMonsterKills.Count == 1
                    && quest.RequiredMonsterKills.First() is { } kills
                    && kills.Monster?.Number == oldMonster
                    && kills.MinimumNumber == oldCount)
                {
                    kills.Monster = monster;
                    kills.MinimumNumber = newCount;
                }
            }
        }

        return ValueTask.CompletedTask;
    }
}
