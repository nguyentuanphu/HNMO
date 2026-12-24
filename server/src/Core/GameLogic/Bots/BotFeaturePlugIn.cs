// <copyright file="BotFeaturePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.PlugIns;

/// <summary>Has the settings of the bots.</summary>
/// <remarks>Missing: the bots.</remarks>
[Guid("6F3A2B91-7C4E-4D88-9A1F-2E5C0B7A4D63")]
[PlugIn]
public class BotFeaturePlugIn : IFeaturePlugIn, ISupportCustomConfiguration<BotConfiguration>, ISupportDefaultCustomConfiguration
{
    /// <inheritdoc />
    public BotConfiguration? Configuration { get; set; }

    /// <summary>Gets the settings of a running game.</summary>
    /// <param name="gameContext">The running game.</param>
    /// <returns>The settings; <c>null</c> if there are none.</returns>
    public static BotConfiguration? GetConfiguration(IGameContext gameContext) => gameContext.PlugInManager.GetActivePlugInsOf<IFeaturePlugIn>().OfType<BotFeaturePlugIn>().FirstOrDefault()?.Configuration;

    /// <inheritdoc />
    public object CreateDefaultConfig() => new BotConfiguration();
}
