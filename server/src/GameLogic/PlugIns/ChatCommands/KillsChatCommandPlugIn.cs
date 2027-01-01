// <copyright file="KillsChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.MonsterKills;
using HNMO.GameLogic.Properties;
using HNMO.PlugIns;

/// <summary>
/// Chat command <c>/kills</c> showing a character's total monster kills and top 5 killed monsters in the current season.
/// </summary>
[Guid("A9D3F1C5-4E7B-4A2D-8C6E-1F9B3D5A7C2E")]
[PlugIn]
[Display(Name = nameof(PlugInResources.KillsChatCommandPlugIn_Name), Description = nameof(PlugInResources.KillsChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, CharacterStatus.Normal)]
public sealed class KillsChatCommandPlugIn : IChatCommandPlugIn
{
    private const string Command = "/kills";

    /// <inheritdoc />
    public string Key => Command;

    /// <inheritdoc />
    public CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <inheritdoc />
    public async ValueTask HandleCommandAsync(Player player, string command)
    {
        var snapshot = MonsterKillCounterPlugIn.GetSnapshot(player, topCount: 5);
        if (snapshot is null)
        {
            return;
        }

        var vi = string.Equals(player.Culture.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase);
        if (snapshot.Total <= 0)
        {
            var emptyText = vi
                ? "Tổng quái đã tiêu diệt: 0."
                : "Total monsters killed: 0.";
            await player.ShowBlueMessageAsync(emptyText).ConfigureAwait(false);
            return;
        }

        var monsters = player.GameContext.Configuration.Monsters;
        var topParts = snapshot.TopMonsters.Select(entry =>
        {
            var name = monsters.FirstOrDefault(m => m.Number == entry.MonsterNumber)?.Designation;
            if (string.IsNullOrWhiteSpace(name))
            {
                name = $"#{entry.MonsterNumber}";
            }

            return $"{name}: {entry.Count:N0}";
        });

        var header = vi
            ? $"Tổng quái đã tiêu diệt: {snapshot.Total:N0} | Top 5: {string.Join(", ", topParts)}"
            : $"Total monsters killed: {snapshot.Total:N0} | Top 5: {string.Join(", ", topParts)}";
        await player.ShowBlueMessageAsync(header).ConfigureAwait(false);
    }
}
