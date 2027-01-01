// <copyright file="LiveEventStreamPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.LiveEventStream;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.PlugIns;

/// <summary>
/// Per-season feature plug-in for the read-only live event map stream (Row 81).
/// Off by default; Blood Castle and Devil Square first; signed-in viewers only, no chat, no hidden GM names.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.LiveEventStreamPlugIn_Name), Description = nameof(PlugInResources.LiveEventStreamPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("7F2A91C4-8B3E-4D05-A612-3E9F4C8B1D20")]
public sealed class LiveEventStreamPlugIn :
    IFeaturePlugIn,
    ISupportCustomConfiguration<LiveEventStreamConfiguration>,
    ISupportDefaultCustomConfiguration
{
    private static readonly LiveEventStreamConfiguration Default = new();

    /// <summary>Shared viewer tracker per plug-in instance.</summary>
    public LiveEventStreamService StreamService { get; } = new();

    /// <inheritdoc />
    public LiveEventStreamConfiguration? Configuration { get; set; }

    /// <summary>Gets the configuration for <paramref name="gameContext"/> (defaults to disabled).</summary>
    public static LiveEventStreamConfiguration For(IGameContext? gameContext)
        => gameContext?.FeaturePlugIns.GetPlugIn<LiveEventStreamPlugIn>()?.Configuration ?? Default;

    /// <inheritdoc />
    public object CreateDefaultConfig() => new LiveEventStreamConfiguration();
}
