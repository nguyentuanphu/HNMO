// <copyright file="MonsterAiRulesPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Configures monster attacker chasing, spawn-area leashing, heal-on-leash, EXP split, and drop ownership behavior.</summary>
[Guid("8f3b2a10-5c4e-4d92-b7a1-2e6f8c9d0315")]
[PlugIn]
[Display(Name = nameof(PlugInResources.MonsterAiRulesPlugIn_Name), Description = nameof(PlugInResources.MonsterAiRulesPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class MonsterAiRulesPlugIn : IFeaturePlugIn, ISupportCustomConfiguration<MonsterAiRulesConfiguration>, ISupportDefaultCustomConfiguration
{
    /// <inheritdoc />
    public MonsterAiRulesConfiguration? Configuration { get; set; }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new MonsterAiRulesConfiguration();

    /// <summary>Gets the active configuration for <paramref name="context"/>, or <c>null</c> when inactive.</summary>
    /// <param name="context">The game context.</param>
    /// <returns>The active settings, if enabled.</returns>
    internal static MonsterAiRulesConfiguration? GetSettings(IGameContext? context)
        => context is not null && new FeaturePlugInContainer(context.PlugInManager).GetPlugIn<MonsterAiRulesPlugIn>() is { } plugIn
            ? plugIn.Configuration ??= new()
            : null;
}
