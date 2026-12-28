// <copyright file="DeduplicatePoisonAndIceEffectsUpdatePlugIn095d.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.PlugIns;

/// <inheritdoc />
[PlugIn]
[Display(Name = PlugInName, Description = PlugInDescription)]
[Guid("3F5B8C0E-6D14-4A9C-AE37-5A4D1F8B6C03")]
public class DeduplicatePoisonAndIceEffectsUpdatePlugIn095d : DeduplicatePoisonAndIceEffectsUpdatePlugInBase
{
    /// <inheritdoc />
    public override string DataInitializationKey => Version095d.DataInitialization.Id;
}
