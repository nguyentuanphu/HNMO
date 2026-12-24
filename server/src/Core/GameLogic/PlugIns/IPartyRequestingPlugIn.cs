// <copyright file="IPartyRequestingPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;

/// <summary>Is called before somebody is asked to join a party, and again before somebody who was asked joins it.</summary>
[Guid("5B9E2C81-4A37-4F60-9D12-8C3E7A1B6F24")]
[PlugInPoint("Party requesting", "Is called before a player is asked to join a party, which can be prevented.")]
public interface IPartyRequestingPlugIn
{
    /// <summary>Is called before the other player is asked, and again when the player agrees. A plug-in which prevents it tells the reason itself.</summary>
    /// <param name="args">The players. If it's cancelled, nobody is asked, or nobody joins.</param>
    /// <returns>The task.</returns>
    ValueTask PartyRequestingAsync(PartyRequestingArgs args);
}
