// <copyright file="NpcTalkPlugInBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using HNMO.Core.PlugIns;
using HNMO.GameLogic.NPC;

/// <summary>Base class for plug-ins which answer for one NPC.</summary>
public abstract class NpcTalkPlugInBase : IPlayerTalkToNpcPlugIn, ISupportCustomConfiguration<NpcTalkPlugInConfiguration>, ISupportDefaultCustomConfiguration
{
    /// <inheritdoc />
    public NpcTalkPlugInConfiguration? Configuration { get; set; }

    /// <summary>Gets the number of the NPC, if the settings have none; <c>null</c> if the plug-in does nothing then.</summary>
    protected virtual short? DefaultNpcNumber => null;

    /// <inheritdoc />
    public object CreateDefaultConfig() => new NpcTalkPlugInConfiguration();

    /// <summary>Gets the plug-in's default NPC number, if any.</summary>
    /// <returns>The default NPC definition number, or <c>null</c>.</returns>
    public short? GetDefaultNpcNumber() => this.DefaultNpcNumber;

    /// <inheritdoc />
    public async ValueTask PlayerTalksToNpcAsync(Player player, NonPlayerCharacter npc, NpcTalkEventArgs eventArgs)
    {
        if (!eventArgs.HasBeenHandled && npc.Definition.Number == (this.Configuration?.Npc?.Number ?? this.DefaultNpcNumber))
        {
            await this.AnswerAsync(player, npc, eventArgs).ConfigureAwait(false);
        }
    }

    /// <summary>Answers a player.</summary>
    /// <param name="player">The player.</param>
    /// <param name="npc">The NPC.</param>
    /// <param name="eventArgs">Says whether the usual window is still needed.</param>
    /// <returns>The task.</returns>
    protected abstract ValueTask AnswerAsync(Player player, NonPlayerCharacter npc, NpcTalkEventArgs eventArgs);
}
