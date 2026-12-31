// <copyright file="Wave2Data110UpdatePlugIn097d.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration;
using HNMO.PlugIns;

/// <summary>
/// Classic 0.97d twin of <see cref="Wave2Data110UpdatePlugIn"/>: removes incompatible Harmony options
/// from socketed item definitions inherited from the shared Season 6 configuration.
/// </summary>
[PlugIn]
[Display(Name = PlugInName, Description = PlugInDescription)]
[Guid("B5F8D203-9E45-4C32-AF16-4D7F92E3C510")]
public class Wave2Data110UpdatePlugIn097d : UpdatePlugInBase
{
    /// <summary>The plug-in name.</summary>
    internal const string PlugInName = "1.1.0 socket harmony cleanup";

    /// <summary>The plug-in description.</summary>
    internal const string PlugInDescription = "Removes incompatible Harmony options from socketed item definitions in Classic 0.97d.";

    /// <inheritdoc />
    public override string Name => PlugInName;

    /// <inheritdoc />
    public override string Description => PlugInDescription;

    /// <inheritdoc />
    public override string DataInitializationKey => Version097d.DataInitialization.Id;

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    public override bool RunsOnNewDatabase => false;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 31, 7, 0, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        Wave2Data110UpdatePlugIn.RemoveHarmonyFromSocketedItems(gameConfiguration);
        return ValueTask.CompletedTask;
    }
}
