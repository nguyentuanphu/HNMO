// <copyright file="SecretOfTheDarkStoneUpdatePlugIn097d.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration;
using HNMO.Persistence.Initialization.Properties;
using HNMO.PlugIns;

/// <summary>
/// Lets monsters from level 72 on drop the Dark Stone in Classic, too. It's the twin of that part of
/// <see cref="ReferenceValuesUpdatePlugIn"/>; its other values belong to the Rage Fighter and Medusa, which Classic doesn't have.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.SecretOfTheDarkStoneUpdatePlugIn097d_Name), Description = nameof(PlugInResources.SecretOfTheDarkStoneUpdatePlugIn097d_Description), ResourceType = typeof(PlugInResources))]
[Guid("3217CAB0-3073-4E5A-8BC8-4F5DADC50B0C")]
public class SecretOfTheDarkStoneUpdatePlugIn097d : UpdatePlugInBase
{
    /// <inheritdoc />
    public override string Name => PlugInResources.SecretOfTheDarkStoneUpdatePlugIn097d_Name;

    /// <inheritdoc />
    public override string Description => PlugInResources.SecretOfTheDarkStoneUpdatePlugIn097d_Description;

    /// <inheritdoc />
    public override string DataInitializationKey => Version097d.DataInitialization.Id;

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 25, 23, 30, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        ReferenceValuesUpdatePlugIn.ApplySecretOfTheDarkStone(gameConfiguration);
        return ValueTask.CompletedTask;
    }
}
