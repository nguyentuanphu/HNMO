// <copyright file="DeduplicateMapSpawnsUpdatePlugIn075.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.PlugIns;

/// <inheritdoc />
[PlugIn]
[Display(Name = PlugInName, Description = PlugInDescription)]
[Guid("9F1B4D6A-2C35-4E8B-D456-0A1B2C3D4E44")]
public class DeduplicateMapSpawnsUpdatePlugIn075 : DeduplicateMapSpawnsUpdatePlugInBase
{
    /// <inheritdoc />
    public override string DataInitializationKey => Version075.DataInitialization.Id;
}
