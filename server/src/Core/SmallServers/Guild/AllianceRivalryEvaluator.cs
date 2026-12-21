// <copyright file="AllianceRivalryEvaluator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GuildServer;

using HNMO.Interfaces;

/// <summary>
/// Evaluates union/rivalry relationships and computes canonical rivalry deltas across loaded guilds.
/// </summary>
internal static class AllianceRivalryEvaluator
{
    public static GuildRelationship ComputeRelationship(
        ResidentGuildRecord? left,
        ResidentGuildRecord? right,
        IEnumerable<ResidentGuildRecord> allLoaded)
    {
        if (left is null || right is null || left.RuntimeId == right.RuntimeId)
        {
            return GuildRelationship.None;
        }

        var leftMaster = left.AllianceMasterGuid;
        var rightMaster = right.AllianceMasterGuid;
        if (leftMaster.HasValue && rightMaster.HasValue && leftMaster.Value == rightMaster.Value)
        {
            return GuildRelationship.Union;
        }

        if (!leftMaster.HasValue && !rightMaster.HasValue)
        {
            return HasDirectEdge(left, right) ? GuildRelationship.Rival : GuildRelationship.None;
        }

        return HasAnyCrossGroupHostility(left, right, allLoaded)
            ? GuildRelationship.Rival
            : GuildRelationship.None;
    }

    public static bool HasAnyCrossGroupHostility(
        ResidentGuildRecord sideA,
        ResidentGuildRecord sideB,
        IEnumerable<ResidentGuildRecord> allLoaded)
    {
        var groupA = CollectAllianceGroup(sideA, allLoaded);
        var groupB = CollectAllianceGroup(sideB, allLoaded);
        foreach (var memberA in groupA)
        {
            foreach (var memberB in groupB)
            {
                if (HasDirectEdge(memberA, memberB))
                {
                    return true;
                }
            }
        }

        return false;
    }

    public static IReadOnlyList<uint> CollectGroupRuntimeIds(
        ResidentGuildRecord anchor,
        IEnumerable<ResidentGuildRecord> allLoaded)
    {
        var group = CollectAllianceGroup(anchor, allLoaded);
        var result = new uint[group.Count];
        for (var i = 0; i < group.Count; i++)
        {
            result[i] = group[i].RuntimeId;
        }

        return result;
    }

    public static HashSet<(uint First, uint Second)> CaptureCanonicalRivalPairs(IReadOnlyCollection<ResidentGuildRecord> loaded)
    {
        var pairs = new HashSet<(uint First, uint Second)>();
        if (loaded.Count < 2)
        {
            return pairs;
        }

        var snapshot = loaded.ToArray();
        for (var i = 0; i < snapshot.Length; i++)
        {
            for (var j = i + 1; j < snapshot.Length; j++)
            {
                var alpha = snapshot[i];
                var beta = snapshot[j];
                if (ComputeRelationship(alpha, beta, snapshot) == GuildRelationship.Rival)
                {
                    var lo = Math.Min(alpha.RuntimeId, beta.RuntimeId);
                    var hi = Math.Max(alpha.RuntimeId, beta.RuntimeId);
                    pairs.Add((lo, hi));
                }
            }
        }

        return pairs;
    }

    public static async ValueTask ReconcileAndPublishAsync(
        HashSet<(uint First, uint Second)> previousPairs,
        IReadOnlyCollection<ResidentGuildRecord> currentLoaded,
        IGuildChangePublisher publisher)
    {
        var updatedPairs = CaptureCanonicalRivalPairs(currentLoaded);
        foreach (var removed in previousPairs)
        {
            if (!updatedPairs.Contains(removed))
            {
                await publisher.GuildHostilityChangedAsync(
                    removed.First,
                    [removed.First],
                    removed.Second,
                    [removed.Second],
                    false).ConfigureAwait(false);
            }
        }

        foreach (var added in updatedPairs)
        {
            if (!previousPairs.Contains(added))
            {
                await publisher.GuildHostilityChangedAsync(
                    added.First,
                    [added.First],
                    added.Second,
                    [added.Second],
                    true).ConfigureAwait(false);
            }
        }
    }

    private static bool HasDirectEdge(ResidentGuildRecord alpha, ResidentGuildRecord beta)
    {
        return alpha.DirectHostileGuid == beta.PersistentId
               || beta.DirectHostileGuid == alpha.PersistentId;
    }

    private static List<ResidentGuildRecord> CollectAllianceGroup(
        ResidentGuildRecord anchor,
        IEnumerable<ResidentGuildRecord> allLoaded)
    {
        var masterId = anchor.AllianceMasterGuid;
        if (!masterId.HasValue)
        {
            return [anchor];
        }

        var members = new List<ResidentGuildRecord>();
        foreach (var candidate in allLoaded)
        {
            if (candidate.AllianceMasterGuid == masterId.Value)
            {
                members.Add(candidate);
            }
        }

        if (members.Count == 0)
        {
            members.Add(anchor);
        }

        return members;
    }
}
