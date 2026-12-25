// <copyright file="UpdateVietnameseNamesUpdatePlugInBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Globalization;
using HNMO.DataModel.Configuration;
using HNMO.Persistence.Initialization.Captions;
using HNMO.Persistence.Initialization.Properties;

/// <summary>
/// Gives the items, monsters, maps and other game data of an existing database the corrected Vietnamese names.
/// Names which the host changed stay as they are.
/// </summary>
public abstract class UpdateVietnameseNamesUpdatePlugInBase : UpdatePlugInBase
{
    /// <inheritdoc />
    public override string Name => PlugInResources.UpdateVietnameseNamesUpdatePlugIn_Name;

    /// <inheritdoc />
    public override string Description => PlugInResources.UpdateVietnameseNamesUpdatePlugIn_Description;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 25, 0, 0, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        ConfigurationNameSources.Register();
        LevelBehindStamp.Remove(gameConfiguration); // first, so that these descriptions count as unchanged
        ConfigurationCaptions.UpdateUnchangedCaptions(gameConfiguration, CultureInfo.GetCultureInfo("vi"));
        return ValueTask.CompletedTask;
    }
}
