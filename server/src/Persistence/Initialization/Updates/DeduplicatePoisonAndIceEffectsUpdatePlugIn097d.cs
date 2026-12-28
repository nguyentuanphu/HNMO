// <copyright file="DeduplicatePoisonAndIceEffectsUpdatePlugIn097d.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.PlugIns;

/// <inheritdoc />
[PlugIn]
[Display(Name = PlugInName, Description = PlugInDescription)]
[Guid("2E4A7B9D-5C03-4F8B-9D26-4F3C0E7A5B02")]
public class DeduplicatePoisonAndIceEffectsUpdatePlugIn097d : DeduplicatePoisonAndIceEffectsUpdatePlugInBase
{
    /// <inheritdoc />
    public override string DataInitializationKey => Version097d.DataInitialization.Id;
}
