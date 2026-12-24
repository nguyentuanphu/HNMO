// <copyright file="ImperialGuardianFeaturePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.MiniGames;

/// <summary>Switches the event of the Imperial Guardian on, and has its settings.</summary>
[Guid("7E3B9C15-2D84-4F60-A1B7-5C9E0D6F2A38")]
[PlugIn]
public class ImperialGuardianFeaturePlugIn : IFeaturePlugIn, ISupportCustomConfiguration<ImperialGuardianEventDefinition>, ISupportDefaultCustomConfiguration
{
    /// <inheritdoc />
    public ImperialGuardianEventDefinition? Configuration { get; set; }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new ImperialGuardianEventDefinition();
}
