// <copyright file="DeduplicateMapSpawnsUpdatePlugIn097d.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.PlugIns;

/// <inheritdoc />
[PlugIn]
[Display(Name = PlugInName, Description = PlugInDescription)]
[Guid("7D9F2B4E-0A13-4C6F-B234-8E9F0A1B2C22")]
public class DeduplicateMapSpawnsUpdatePlugIn097d : DeduplicateMapSpawnsUpdatePlugInBase
{
    /// <inheritdoc />
    public override string DataInitializationKey => Version097d.DataInitialization.Id;
}
