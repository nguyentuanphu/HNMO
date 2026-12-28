// <copyright file="DeduplicatePoisonAndIceEffectsUpdatePlugIn075.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.PlugIns;

/// <inheritdoc />
[PlugIn]
[Display(Name = PlugInName, Description = PlugInDescription)]
[Guid("4A6C9D1F-7E25-4B0D-BF48-6B5E2A9C7D04")]
public class DeduplicatePoisonAndIceEffectsUpdatePlugIn075 : DeduplicatePoisonAndIceEffectsUpdatePlugInBase
{
    /// <inheritdoc />
    public override string DataInitializationKey => Version075.DataInitialization.Id;
}
