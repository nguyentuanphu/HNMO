// <copyright file="IPlanFeatureSwitches.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

/// <summary>Host plan/license feature switches controlling opt-in gameplay systems.</summary>
public interface IPlanFeatureSwitches
{
    /// <summary>Gets a value indicating whether normal Guild Wars are enabled.</summary>
    bool GuildWar { get; }

    /// <summary>Gets a value indicating whether Guild Battle Soccer matches are enabled.</summary>
    bool GuildSoccer { get; }

    /// <summary>Gets a value indicating whether Castle Siege is enabled.</summary>
    bool CastleSiege { get; }

    /// <summary>Gets a value indicating whether the Item Market is enabled.</summary>
    bool ItemMarket { get; }

    /// <summary>Gets a value indicating whether Multi-Vault pages are enabled.</summary>
    bool MultiVault { get; }

    /// <summary>Gets a value indicating whether offline leveling is enabled.</summary>
    bool OffLevel { get; }

    /// <summary>Gets a value indicating whether Ultimate Auto-Play extensions are enabled.</summary>
    bool UltimateAutoPlay { get; }

    /// <summary>Gets a value indicating whether the VIP system is enabled.</summary>
    bool VipSystem { get; }
}
