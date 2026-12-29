// <copyright file="HostFeatureSwitches.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>Configurable host plan/license feature switches with per-<see cref="IGameContext"/> scoping.</summary>
public sealed class HostFeatureSwitches : IPlanFeatureSwitches
{
    private static readonly ConditionalWeakTable<IGameContext, IPlanFeatureSwitches> PerContext = [];

    /// <summary>Gets the default switch set with all features enabled for backward compatibility.</summary>
    public static HostFeatureSwitches Default { get; } = new();

    /// <inheritdoc />
    public bool GuildWar { get; set; } = true;

    /// <inheritdoc />
    public bool GuildSoccer { get; set; } = true;

    /// <inheritdoc />
    public bool CastleSiege { get; set; } = true;

    /// <inheritdoc />
    public bool ItemMarket { get; set; } = true;

    /// <inheritdoc />
    public bool MultiVault { get; set; } = true;

    /// <inheritdoc />
    public bool OffLevel { get; set; } = true;

    /// <inheritdoc />
    public bool UltimateAutoPlay { get; set; } = true;

    /// <inheritdoc />
    public bool VipSystem { get; set; } = true;

    /// <summary>Gets or sets unknown or future JSON fields preserved across round-trips.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }

    /// <summary>Assigns feature switches to <paramref name="context"/> (or clears them to restore defaults when <c>null</c>).</summary>
    /// <param name="context">The game context.</param>
    /// <param name="switches">The switches to associate with <paramref name="context"/>.</param>
    public static void SetFor(IGameContext context, IPlanFeatureSwitches? switches)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (switches is null)
        {
            PerContext.Remove(context);
        }
        else
        {
            PerContext.AddOrUpdate(context, switches);
        }
    }

    /// <summary>Gets the active feature switches for <paramref name="context"/>, defaulting to all enabled.</summary>
    /// <param name="context">The game context.</param>
    /// <returns>The active <see cref="IPlanFeatureSwitches"/> instance.</returns>
    public static IPlanFeatureSwitches GetFor(IGameContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return PerContext.TryGetValue(context, out var switches) ? switches : Default;
    }

    /// <summary>Returns whether a specific license feature switch is enabled for <paramref name="context"/>.</summary>
    /// <param name="context">The game context.</param>
    /// <param name="selector">Selector reading the target switch.</param>
    /// <returns><c>true</c> if enabled; otherwise, <c>false</c>.</returns>
    public static bool IsEnabled(IGameContext context, Func<IPlanFeatureSwitches, bool> selector)
    {
        ArgumentNullException.ThrowIfNull(selector);
        return selector(GetFor(context));
    }
}
