// <copyright file="SelfDefensePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Lets a player who was attacked by another one defend itself without a penalty. Without this plug-in nobody has this right.</summary>
[Guid("BA4753EA-4D2B-488C-BB6B-4A127E28630A")]
[PlugIn]
[Display(Name = nameof(PlugInResources.SelfDefensePlugIn_Name), Description = nameof(PlugInResources.SelfDefensePlugIn_Description), ResourceType = typeof(PlugInResources))]
public class SelfDefensePlugIn : IPeriodicTaskPlugIn, ISupportCustomConfiguration<SelfDefensePlugInConfiguration>, ISupportDefaultCustomConfiguration
{
    /// <inheritdoc />
    public SelfDefensePlugInConfiguration? Configuration { get; set; }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new SelfDefensePlugInConfiguration();

    /// <inheritdoc />
    /// <remarks>It tells both players when a self-defense is over.</remarks>
    public ValueTask ExecuteTaskAsync(GameContext gameContext)
    {
        foreach (var notice in gameContext.SelfDefense.RemoveExpired())
        {
            PlayerKilling.Tell(notice);
        }

        return default;
    }

    /// <inheritdoc />
    public void ForceStart()
    {
        // There is nothing to start.
    }

    /// <summary>Gets how long a self-defense lasts.</summary>
    /// <param name="gameContext">The running game.</param>
    /// <returns>The time; <c>null</c> if the plug-in is off.</returns>
    internal static TimeSpan? GetTimeout(IGameContext gameContext)
        => gameContext.PlugInManager.GetActivePlugInsOf<IPeriodicTaskPlugIn>().OfType<SelfDefensePlugIn>().FirstOrDefault() is { } plugIn
            ? (plugIn.Configuration ??= new SelfDefensePlugInConfiguration()).SelfDefenseTimeOut
            : null;
}
