// <copyright file="RabbitInvasionPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.InvasionEvents;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Lets lunar rabbits appear in one of three towns on a schedule.</summary>
[Guid("87D2F4C1-3A65-4E8B-9C14-2B7E50A9D3F1")]
[PlugIn]
[Display(Name = nameof(PlugInResources.RabbitInvasionPlugIn_Name), Description = nameof(PlugInResources.RabbitInvasionPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class RabbitInvasionPlugIn : SimpleInvasionPlugIn, IDisabledByDefault
{
    /// <summary>Initializes a new instance of the <see cref="RabbitInvasionPlugIn"/> class.</summary>
    public RabbitInvasionPlugIn()
    {
    }

    /// <summary>Initializes a new instance of the <see cref="RabbitInvasionPlugIn"/> class with its own random source.</summary>
    /// <param name="random">The random source.</param>
    public RabbitInvasionPlugIn(IRandomizer random)
        : base(random)
    {
    }

    /// <inheritdoc />
    protected override ushort? AnnouncedMonsterId => 420;

    /// <inheritdoc />
    public override object CreateDefaultConfig() => InvasionConfigurationDefaults.Rabbit;
}
