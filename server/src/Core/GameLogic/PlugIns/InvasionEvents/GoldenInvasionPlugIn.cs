// <copyright file="GoldenInvasionPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.InvasionEvents;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Lets golden monsters come to several maps, and a golden dragon to one of three.</summary>
[Guid("06D18A9E-2919-4C17-9DBC-6E4F7756495C")]
[PlugIn]
[Display(Name = nameof(PlugInResources.GoldenInvasionPlugIn_Name), Description = nameof(PlugInResources.GoldenInvasionPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class GoldenInvasionPlugIn : SimpleInvasionPlugIn
{
    /// <summary>Initializes a new instance of the <see cref="GoldenInvasionPlugIn"/> class.</summary>
    public GoldenInvasionPlugIn()
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GoldenInvasionPlugIn"/> class with its own random source.</summary>
    /// <param name="random">The random source.</param>
    public GoldenInvasionPlugIn(IRandomizer random)
        : base(random)
    {
    }

    /// <inheritdoc />
    protected override MapEventType? EventType => MapEventType.GoldenDragonInvasion;

    /// <inheritdoc />
    protected override IReadOnlyList<ushort> EventDisplayMapIds => InvasionConfigurationDefaults.DragonMapIds;

    /// <inheritdoc />
    protected override ushort? AnnouncedMonsterId => 79;

    /// <inheritdoc />
    public override object CreateDefaultConfig() => InvasionConfigurationDefaults.Golden;
}
