// <copyright file="MiniGameReward.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

/// <summary>
/// A reward of a mini game.
/// </summary>
[Cloneable]
public partial class MiniGameReward
{
    /// <summary>Gets or sets the rank, if there is one.</summary>
    public int? Rank { get; set; }

    /// <summary>Gets or sets the type of the reward.</summary>
    public MiniGameRewardType RewardType { get; set; }

    /// <summary>Gets or sets the amount of the reward.</summary>
    public int RewardAmount { get; set; }

    /// <summary>Gets or sets the required success.</summary>
    public MiniGameSuccessFlags RequiredSuccess { get; set; }

    /// <summary>Gets or sets the drop group of the item.</summary>
    public virtual DropItemGroup? ItemReward { get; set; }

    /// <summary>Gets or sets the monster whose kill is required.</summary>
    public virtual MonsterDefinition? RequiredKill { get; set; }

    /// <inheritdoc />
    public override string ToString()
    {
        var rank = this.Rank is { } value ? $"Rank {value}: " : string.Empty;
        var success = this.RequiredSuccess > 0 ? $"{this.RequiredSuccess}: " : string.Empty;
        var item = this.ItemReward is { } group ? $" {group.Description}" : string.Empty;
        return $"{rank}{success}{this.RewardType} {this.RewardAmount}{item}";
    }
}
