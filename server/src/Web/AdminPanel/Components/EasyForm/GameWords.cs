// <copyright file="GameWords.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Components.EasyForm;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns.Missions;
using HNMO.Persistence;
using HNMO.Web.Shared.Components.Form;
using HNMO.Web.Shared.Components.GamePictures;

/// <summary>
/// Words for things which the settings store as numbers, for the sentences of the pages.
/// </summary>
/// <param name="configuration">The game data of the season being edited.</param>
public sealed class GameWords(GameConfiguration? configuration)
{
    private readonly Dictionary<(GamePictureKind Kind, int Group, int Number), string?> _names = new();

    /// <summary>Creates the words of the program's own game data. The Shared Host has none, so it shows numbers.</summary>
    /// <param name="source">The source of the game data.</param>
    /// <returns>The words.</returns>
    public static async Task<GameWords> LoadAsync(IDataSource<GameConfiguration> source) =>
        new(await source.GetOwnerUnlessSharedHostAsync().ConfigureAwait(false));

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

        if (configuration is null)
        {
            return group > 0 ? $"{group}/{number}" : number.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        return name ?? EventText.L("something unknown in this season", "thứ không có trong season này");
    }

    /// <summary>Gets the names of the few items which are another item at a certain level.</summary>
    /// <param name="group">The item group.</param>
    /// <param name="number">The number.</param>
    /// <param name="level">The level.</param>
    /// <returns>The English and the Vietnamese name, or <see langword="null"/>.</returns>
    public static (string En, string Vi)? NamesAtLevel(int group, int number, int level) => (group, number, level) switch
    {
        (14, 11, >= 8 and <= 12) => ($"Box of Kundun +{level - 7}", $"Hộp Kundun +{level - 7}"),
        (14, 21, 3) => ("Sign of Lord", "Huy hiệu Chúa Tể"),
        _ => null,
    };

    /// <summary>Gets the name of an item with its level.</summary>
    /// <param name="group">The item group.</param>
    /// <param name="number">The number.</param>
    /// <param name="level">The level; below 0 for any level.</param>
    /// <returns>The name.</returns>
    public string ItemWithLevel(int group, int number, int level) =>
        NamesAtLevel(group, number, level) is { } names
            ? EventText.L(names.En, names.Vi)
            : this.Name(GamePictureKind.Item, group, number) + (level > 0 ? $" +{level}" : string.Empty);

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

        IEnumerable<MissionItemReward> items = itemsText is null ? reward.Items : MissionConfigurationText.TryParseItems(itemsText, out var edited) ? edited : [];
        parts.AddRange(items.Select(item => $"{item.Count} × {this.Name(GamePictureKind.Item, item.Group, item.Number)}{(item.Level > 0 ? $" +{item.Level}" : null)}"));

        return EventText.And(parts);
    }

    /// <summary>Gets a reward as a sentence.</summary>
    /// <param name="reward">The reward.</param>
    /// <param name="itemsText">Its items as edited.</param>
    /// <returns>The sentence.</returns>
    public string RewardSentence(MissionReward reward, string? itemsText = null) =>
        this.Reward(reward, itemsText) is { Length: > 0 } words ? string.Format(EventText.L("Reward: {0}.", "Thưởng: {0}."), words) : EventText.L("No reward.", "Không có thưởng.");
}
