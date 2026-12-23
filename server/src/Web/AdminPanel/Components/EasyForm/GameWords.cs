// <copyright file="GameWords.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Components.EasyForm;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns.Missions;
using HNMO.Web.Shared.Components.Form;
using HNMO.Web.Shared.Components.GamePictures;

/// <summary>
/// Words for things which the settings store as numbers, for the sentences of the pages.
/// </summary>
/// <param name="configuration">The game data of the season being edited.</param>
public sealed class GameWords(GameConfiguration? configuration)
{
    private readonly Dictionary<(GamePictureKind Kind, int Group, int Number), string?> _names = new();

    /// <summary>Gets the name of a monster, map, item or skill.</summary>
    /// <param name="kind">What it is.</param>
    /// <param name="group">The item group; 0 for everything else.</param>
    /// <param name="number">The number.</param>
    /// <returns>The name in the language of the page.</returns>
    public string Name(GamePictureKind kind, int group, int number)
    {
        if (!this._names.TryGetValue((kind, group, number), out var name))
        {
            name = configuration is null ? null : GameObjectChoice.Find(configuration, kind, group, number)?.DisplayName;
            this._names[(kind, group, number)] = name;
        }

        return name ?? EventText.L("something unknown in this season", "thứ không có trong mùa này");
    }

    /// <summary>Gets a reward in words, without a full stop.</summary>
    /// <param name="reward">The reward.</param>
    /// <param name="itemsText">Its items as edited; <see langword="null"/> takes them from the reward.</param>
    /// <returns>The words, or an empty text when there is nothing.</returns>
    public string Reward(MissionReward reward, string? itemsText = null)
    {
        var parts = new List<string>();
        if (reward.Zen > 0 || reward.Coins > 0)
        {
            parts.Add(EventText.Reward(reward.Coins, reward.CoinType, reward.Zen));
        }

        if (MissionConfigurationText.TryParseItems(itemsText ?? MissionConfigurationText.FormatItems(reward.Items), out var items))
        {
            parts.AddRange(items.Select(item => $"{item.Count} × {this.Name(GamePictureKind.Item, item.Group, item.Number)}{(item.Level > 0 ? $" +{item.Level}" : null)}"));
        }

        return EventText.And(parts);
    }

    /// <summary>Gets a reward as a sentence.</summary>
    /// <param name="reward">The reward.</param>
    /// <param name="itemsText">Its items as edited.</param>
    /// <returns>The sentence.</returns>
    public string RewardSentence(MissionReward reward, string? itemsText = null) =>
        this.Reward(reward, itemsText) is { Length: > 0 } words ? string.Format(EventText.L("Reward: {0}.", "Thưởng: {0}."), words) : EventText.L("No reward.", "Không có thưởng.");
}
