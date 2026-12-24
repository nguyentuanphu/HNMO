// <copyright file="RedDragonInvasionPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.InvasionEvents;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Lets red dragons come to one of three maps.</summary>
[Guid("548A76CC-242C-441C-BC9D-6C22745A2D72")]
[PlugIn]
[Display(Name = nameof(PlugInResources.RedDragonInvasionPlugIn_Name), Description = nameof(PlugInResources.RedDragonInvasionPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class RedDragonInvasionPlugIn : SimpleInvasionPlugIn
{
    /// <summary>Initializes a new instance of the <see cref="RedDragonInvasionPlugIn"/> class.</summary>
    public RedDragonInvasionPlugIn()
    {
    }

    /// <summary>Initializes a new instance of the <see cref="RedDragonInvasionPlugIn"/> class with its own random source.</summary>
    /// <param name="random">The random source.</param>
    public RedDragonInvasionPlugIn(IRandomizer random)
        : base(random)
    {
    }

    /// <inheritdoc />
    protected override MapEventType? EventType => MapEventType.RedDragonInvasion;

    /// <inheritdoc />
    protected override IReadOnlyList<ushort> EventDisplayMapIds => InvasionConfigurationDefaults.DragonMapIds;

    /// <inheritdoc />
    protected override bool IsEventOnlyOnAnnouncedMaps => true;

    /// <inheritdoc />
    protected override ushort? AnnouncedMonsterId => 44;

    /// <inheritdoc />
    public override object CreateDefaultConfig() => InvasionConfigurationDefaults.RedDragon;
}
