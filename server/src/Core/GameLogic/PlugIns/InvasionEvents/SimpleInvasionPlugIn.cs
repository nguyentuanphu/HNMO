// <copyright file="SimpleInvasionPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.InvasionEvents;

/// <summary>Base class for invasions without settings of their own.</summary>
/// <param name="random">The random source; by default the static one.</param>
public abstract class SimpleInvasionPlugIn(IRandomizer? random = null) : BaseInvasionPlugIn<PeriodicInvasionConfiguration>(random);
