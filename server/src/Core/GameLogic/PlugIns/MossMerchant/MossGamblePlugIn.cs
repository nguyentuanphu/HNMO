// <copyright file="MossGamblePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.MossMerchant;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Properties;

/// <summary>Handles Moss the Merchant (NPC #492) gamble vouchers (13:71..75).</summary>
[Guid("B2D84E71-9C43-4F65-8A12-5D9C3B4E7092")]
[PlugIn]
[Display(Name = nameof(PlugInResources.MossGamblePlugIn_Name), Description = nameof(PlugInResources.MossGamblePlugIn_Description), ResourceType = typeof(PlugInResources))]
public class MossGamblePlugIn : INpcItemPurchasePlugIn, ISupportCustomConfiguration<MossGambleConfiguration>, ISupportDefaultCustomConfiguration
{
    private const short MossNpcNumber = 492;
    private static readonly int[] TierWeights = [560_000, 380_000, 50_000, 9_980, 20];
    private static readonly int[] ExcellentWeights = [10, 20, 20, 20, 20, 10];

    /// <inheritdoc />
    public MossGambleConfiguration? Configuration { get; set; }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new MossGambleConfiguration();

    /// <inheritdoc />
    public ValueTask BeforePurchaseAsync(Player player, NonPlayerCharacter merchant, NpcItemPurchaseArgs eventArgs)
    {
        var cfg = this.Configuration ?? new MossGambleConfiguration();
        if (!cfg.Enabled || merchant.Definition.Number != MossNpcNumber)
        {
            return default;
        }

        var def = eventArgs.StoreItem.Definition;
        if (def is not { Group: 13, Number: >= 71 and <= 75 })
        {
            return default;
        }

        eventArgs.Price = cfg.PriceZen;
        var tier = RollTier(Rand.GetRandomizer());
        if (tier == 4)
        {
            var talisman = player.GameContext.Configuration.Items.FirstOrDefault(i => i.Group == 14 && i.Number == 96);
            if (talisman is not null)
            {
                var reward = new TemporaryItem { Definition = talisman, Durability = 1 };
                eventArgs.ReplacementItem = reward;
                return default;
            }
        }

        var targetGroups = def.Number switch
        {
            71 => new byte[] { 0, 2, 3 },
            72 => new byte[] { 5 },
            73 => new byte[] { 4 },
            74 => new byte[] { 2 },
            75 => new byte[] { 5 },
            _ => new byte[] { 0 },
        };

        var candidates = player.GameContext.Configuration.Items
            .Where(i => Array.IndexOf(targetGroups, i.Group) >= 0)
            .ToList();
        if (candidates.Count > 0)
        {
            var picked = candidates[Rand.GetRandomizer().NextInt(0, candidates.Count)];
            var reward = new TemporaryItem { Definition = picked, Durability = picked.Durability };
            if (tier < 3 && cfg.UseWeightedExcellentSelection)
            {
                _ = RollWeightedIndex(Rand.GetRandomizer(), ExcellentWeights);
            }

            eventArgs.ReplacementItem = reward;
        }

        return default;
    }

    /// <inheritdoc />
    public ValueTask AfterPurchaseAsync(Player player, NonPlayerCharacter merchant, NpcItemPurchaseArgs eventArgs, Item boughtItem)
        => default;

    private static int RollTier(IRandomizer random) => RollWeightedIndex(random, TierWeights);

    private static int RollWeightedIndex(IRandomizer random, int[] weights)
    {
        var total = weights.Sum();
        var roll = random.NextInt(0, total);
        var acc = 0;
        for (var i = 0; i < weights.Length; i++)
        {
            acc += weights[i];
            if (roll < acc)
            {
                return i;
            }
        }

        return weights.Length - 1;
    }
}
