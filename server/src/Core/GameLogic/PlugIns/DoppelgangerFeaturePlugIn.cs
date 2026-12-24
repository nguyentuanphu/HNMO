// <copyright file="DoppelgangerFeaturePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.MiniGames;

/// <summary>Switches the Doppelganger event on, and has its settings.</summary>
[Guid("A4C7E2D9-3B5F-4E81-9C06-7D1F2B8E5A43")]
[PlugIn]
public class DoppelgangerFeaturePlugIn : IFeaturePlugIn, ISupportCustomConfiguration<DoppelgangerEventDefinition>, ISupportDefaultCustomConfiguration
{
    /// <inheritdoc />
    public DoppelgangerEventDefinition? Configuration { get; set; }

    /// <inheritdoc />
    /// <remarks>Here nobody knows the monsters. They come with the default data.</remarks>
    public object CreateDefaultConfig() => DoppelgangerDefaults.Create([]);
}
