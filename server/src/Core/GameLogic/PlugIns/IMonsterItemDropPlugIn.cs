// <copyright file="IMonsterItemDropPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;

/// <summary>Is called before a monster drops an item.</summary>
[Guid("2E90D8A9-96BD-41FF-82B9-7A9D97CE817E")]
[PlugInPoint("Monster item dropping", "Is called before a monster drops an item, which can be prevented.")]
public interface IMonsterItemDropPlugIn
{
    /// <summary>Is called before the item lies on the map.</summary>
    /// <param name="args">The item. If it's cancelled, nothing is dropped.</param>
    /// <returns>The task.</returns>
    ValueTask MonsterItemDropAsync(MonsterItemDropArgs args);
}
