// <copyright file="BotProgression.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;

/// <summary>How bots use their points.</summary>
public static class BotProgression
{
    /// <summary>Gets how many points a stat can take at all.</summary>
    /// <param name="name">The name of the character.</param>
    /// <param name="stat">The stat.</param>
    /// <param name="hasResets">Whether the server has resets. Then the vitality has a limit of its own.</param>
    /// <returns>The number of points.</returns>
    public static int GetCapacity(string name, StatAttributeDefinition stat, bool hasResets)
    {
        var maximum = stat.Attribute!.MaximumValue is { } value and < int.MaxValue ? (int)value : int.MaxValue;
        if (stat.Attribute == Stats.BaseVitality && hasResets)
        {
            maximum = Math.Min(maximum, BotBuild.GetVitalityTarget(name));
        }

        return Math.Max(0, maximum - (int)stat.BaseValue);
    }

    /// <summary>Splits points among the stats.</summary>
    /// <param name="points">The points.</param>
    /// <param name="weights">The parts of the stats, with the most important one first.</param>
    /// <param name="invested">What each stat has got before.</param>
    /// <param name="capacities">How much each stat can still take; without a limit if it isn't named.</param>
    /// <param name="minimums">What each stat needs for the items, before the parts count.</param>
    /// <returns>The points of each stat which gets some. The sum is smaller than the points if nothing can take more.</returns>
    public static IReadOnlyDictionary<AttributeDefinition, int> SplitPoints(
        int points,
        IReadOnlyList<(AttributeDefinition Stat, int Weight)> weights,
        IReadOnlyDictionary<AttributeDefinition, int> invested,
        IReadOnlyDictionary<AttributeDefinition, int> capacities,
        IReadOnlyDictionary<AttributeDefinition, int> minimums)
    {
        var shares = weights.Select(x => new Share(x.Stat, x.Weight))
            .Concat(minimums.Keys.Where(x => weights.All(y => y.Stat != x)).Select(x => new Share(x, 0)))
            .ToList();
        foreach (var share in shares)
        {
            share.Invested = invested.GetValueOrDefault(share.Stat);
            share.Capacity = Math.Max(0, capacities.GetValueOrDefault(share.Stat, int.MaxValue));
        }

        var remaining = Math.Max(0, points);
        remaining -= GiveMinimums(shares, minimums, remaining);
        while (remaining > 0 && GiveByWeight(shares, remaining) is > 0 and var given)
        {
            remaining -= given;
        }

        return shares.Where(x => x.Given > 0).ToDictionary(x => x.Stat, x => x.Given);
    }

    private static int GiveMinimums(List<Share> shares, IReadOnlyDictionary<AttributeDefinition, int> minimums, int points)
    {
        var needs = shares.ConvertAll(x => (long)Math.Clamp(minimums.GetValueOrDefault(x.Stat) - x.Invested, 0, x.Capacity));
        var sum = needs.Sum();
        if (sum <= points)
        {
            shares.Zip(needs).ToList().ForEach(x => x.First.Given = (int)x.Second);
            return (int)sum;
        }

        shares.Zip(needs).ToList().ForEach(x => x.First.Given = (int)(points * x.Second / sum));
        var rest = points - shares.Sum(x => x.Given);
        foreach (var (share, _) in shares.Zip(needs).OrderByDescending(x => (points * x.Second) % sum).Take(rest))
        {
            share.Given++;
        }

        return points;
    }

    /// <summary>Gives each stat what is missing to its part of all points of the character, or one point if that's nothing for all.</summary>
    private static int GiveByWeight(List<Share> shares, int points)
    {
        var active = shares.Where(x => x.Weight > 0 && x.Given < x.Capacity).ToList();
        long weight;
        long total;
        do
        {
            weight = active.Sum(x => (long)x.Weight);
            total = points + active.Sum(x => x.Sum);
        }
        while (active.Find(x => x.Sum * weight > total * x.Weight) is { } ahead && active.Remove(ahead));
        if (weight <= 0)
        {
            return 0;
        }

        var given = 0;
        foreach (var share in active)
        {
            var more = (int)Math.Clamp((total * share.Weight / weight) - share.Sum, 0, share.Capacity - share.Given);
            share.Given += more;
            given += more;
        }

        if (given == 0)
        {
            active.MaxBy(x => (total * x.Weight) - (x.Sum * weight))!.Given++;
            given = 1;
        }

        return given;
    }

    private sealed class Share(AttributeDefinition stat, int weight)
    {
        public AttributeDefinition Stat { get; } = stat;

        public int Weight { get; } = weight;

        public int Invested { get; set; }

        public int Capacity { get; set; }

        public int Given { get; set; }

        public long Sum => (long)this.Invested + this.Given;
    }
}
