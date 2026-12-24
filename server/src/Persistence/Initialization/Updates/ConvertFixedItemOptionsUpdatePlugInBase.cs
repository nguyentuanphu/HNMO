// <copyright file="ConvertFixedItemOptionsUpdatePlugInBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns.FixedItemOptions;
using HNMO.Persistence.Initialization.Properties;
using HNMO.PlugIns;

/// <summary>
/// Converts the excellent options of the saved fixed item option rules once, so that they keep giving the same options.
/// </summary>
public abstract class ConvertFixedItemOptionsUpdatePlugInBase : UpdatePlugInBase
{
    /// <inheritdoc />
    public override string Name => PlugInResources.ConvertFixedItemOptionsUpdatePlugIn_Name;

    /// <inheritdoc />
    public override string Description => PlugInResources.ConvertFixedItemOptionsUpdatePlugIn_Description;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 24, 2, 0, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    protected override async ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        var id = typeof(FixedItemOptionsPlugIn).GUID;
        var row = gameConfiguration.PlugInConfigurations.FirstOrDefault(p => p.TypeId == id)
                  ?? (await context.GetAsync<PlugInConfiguration>().ConfigureAwait(false)).FirstOrDefault(p => p.TypeId == id);
        if (row is not null && FixedItemOptionsConversion.Convert(row.CustomConfiguration) is { } converted)
        {
            row.CustomConfiguration = converted;
        }
    }
}
