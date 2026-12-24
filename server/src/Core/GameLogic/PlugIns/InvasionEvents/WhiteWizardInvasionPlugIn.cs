// <copyright file="WhiteWizardInvasionPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.InvasionEvents;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Lets a white wizard come to one of three maps with an army.</summary>
[Guid("4B5D0F55-5B26-4447-B9C0-C272E5D0A141")]
[PlugIn]
[Display(Name = nameof(PlugInResources.WhiteWizardInvasionPlugIn_Name), Description = nameof(PlugInResources.WhiteWizardInvasionPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class WhiteWizardInvasionPlugIn : SimpleInvasionPlugIn
{
    /// <summary>Initializes a new instance of the <see cref="WhiteWizardInvasionPlugIn"/> class.</summary>
    public WhiteWizardInvasionPlugIn()
    {
    }

    /// <summary>Initializes a new instance of the <see cref="WhiteWizardInvasionPlugIn"/> class with its own random source.</summary>
    /// <param name="random">The random source.</param>
    public WhiteWizardInvasionPlugIn(IRandomizer random)
        : base(random)
    {
    }

    /// <inheritdoc />
    protected override ushort? AnnouncedMonsterId => 135;

    /// <inheritdoc />
    public override object CreateDefaultConfig() => InvasionConfigurationDefaults.WhiteWizard;
}
