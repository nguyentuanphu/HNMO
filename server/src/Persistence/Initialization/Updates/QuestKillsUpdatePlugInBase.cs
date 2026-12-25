// <copyright file="QuestKillsUpdatePlugInBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Quests;
using HNMO.Interfaces;
using HNMO.Persistence.Initialization.Properties;

/// <summary>
/// Corrects which and how many monsters ten kinds of quests of the groups 15 and 18 ask for, in existing databases.
/// </summary>
/// <remarks>
/// A quest is only changed when it still asks for what HNMO created, so one which the host changed is kept. The requirements are
/// changed in place, so the kills which a character has already for a quest in progress stay.
/// </remarks>
public abstract class QuestKillsUpdatePlugInBase : UpdatePlugInBase
{
    /// <summary>Gets the changed quests: the group and number, and the monsters and counts before and now.</summary>
    internal static IReadOnlyList<(short Group, short Quest, (short Monster, int Count)[] Old, (short Monster, int Count)[] New)> Changes { get; } =
    [
        (15, 3, [(422, 50), (19, 50)], [(423, 50), (20, 50)]),
        (15, 4, [(423, 50), (20, 50)], [(422, 50), (19, 50)]),
        (15, 36, [(10, 50), (18, 30)], [(10, 50), (18, 30), (8, 50)]),
        (15, 38, [(10, 50), (18, 30)], [(10, 50), (18, 30), (8, 50)]),
        (15, 96, [(35, 30), (38, 20)], [(35, 30), (38, 20), (40, 50)]),
        (15, 98, [(35, 30), (38, 20)], [(35, 30), (38, 20), (40, 50)]),
        (18, 7, [(419, 15)], [(421, 15)]),
        (18, 37, [(9, 50)], [(17, 50)]),
        (18, 56, [(18, 50)], [(18, 15)]),
        (18, 57, [(8, 15)], [(8, 50)]),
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
        foreach (var (group, number, old, @new) in Changes)
        {
            foreach (var quest in gameConfiguration.Monsters.SelectMany(m => m.Quests).Where(q => q.Group == group && q.Number == number).Distinct())
            {
                Correct(context, gameConfiguration, quest, old, @new);
            }
        }

        return ValueTask.CompletedTask;
    }

    private static void Correct(IContext context, GameConfiguration gameConfiguration, QuestDefinition quest, (short Monster, int Count)[] old, (short Monster, int Count)[] @new)
    {
        var requirements = old.Select(o => quest.RequiredMonsterKills.FirstOrDefault(k => k.Monster?.Number == o.Monster && k.MinimumNumber == o.Count)).ToList();
        var monsters = @new.Select(n => gameConfiguration.Monsters.FirstOrDefault(m => m.Number == n.Monster)).ToList();
        if (quest.RequiredMonsterKills.Count != old.Length || requirements.Contains(null) || monsters.Contains(null))
        {
            return;
        }

        for (var i = 0; i < @new.Length; i++)
        {
            if (i >= old.Length)
            {
                quest.WithMonsterKillRequirement(@new[i].Count, @new[i].Monster, context, gameConfiguration);
                continue;
            }

            requirements[i]!.Monster = monsters[i];
            requirements[i]!.MinimumNumber = @new[i].Count;
        }
    }
}
