// <copyright file="ConsistentVietnameseNamesUpdatePlugInBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Linq.Expressions;
using System.Threading.Tasks;
using HNMO.DataModel.Configuration;
using HNMO.Interfaces;
using HNMO.Persistence.Initialization.Captions;
using HNMO.Persistence.Initialization.Properties;

/// <summary>
/// Updates untouched Vietnamese captions and drop group descriptions on existing databases so each
/// game entity keeps one consistent Vietnamese name. Host-customized texts stay as they are.
/// </summary>
public abstract class ConsistentVietnameseNamesUpdatePlugInBase : UpdatePlugInBase
{
    private static readonly Dictionary<string, Expression<Func<string>>> LegacyVietnameseDropGroupReplacements = new(StringComparer.Ordinal)
    {
        ["Linh hồn quạ đen"] = () => DropGroupDescriptions.DarkRavenSpirit,
        ["Nhóm vật phẩm rơi ra cho Biểu tượng Kundun (Cấp 1)"] = () => DropGroupDescriptions.TheDropItemGroupForSymbolOfKundunLevel1,
        ["Nhóm vật phẩm rơi ra cho Biểu tượng Kundun (Cấp 2)"] = () => DropGroupDescriptions.TheDropItemGroupForSymbolOfKundunLevel2,
        ["Nhóm vật phẩm rơi ra cho Biểu tượng Kundun (Cấp 3)"] = () => DropGroupDescriptions.TheDropItemGroupForSymbolOfKundunLevel3,
        ["Nhóm vật phẩm rơi ra cho Biểu tượng Kundun (Cấp 4)"] = () => DropGroupDescriptions.TheDropItemGroupForSymbolOfKundunLevel4,
        ["Nhóm vật phẩm rơi ra cho Biểu tượng Kundun (Cấp 5)"] = () => DropGroupDescriptions.TheDropItemGroupForSymbolOfKundunLevel5,
        ["Nhóm vật phẩm rơi ra cho Biểu tượng Kundun (Cấp 6)"] = () => DropGroupDescriptions.TheDropItemGroupForSymbolOfKundunLevel6,
        ["Nhóm vật phẩm rơi ra cho Biểu tượng Kundun (Cấp 7)"] = () => DropGroupDescriptions.TheDropItemGroupForSymbolOfKundunLevel7,
    };

    /// <inheritdoc />
    public override string Name => PlugInResources.UpdateVietnameseNamesUpdatePlugIn_Name;

    /// <inheritdoc />
    public override string Description => PlugInResources.UpdateVietnameseNamesUpdatePlugIn_Description;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 27, 0, 0, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        ConfigurationNameSources.Register();
        ConfigurationCaptions.UpdateUnchangedCaptions(gameConfiguration, CultureInfo.GetCultureInfo("vi"));

        var groups = gameConfiguration.DropItemGroups
            .Concat(gameConfiguration.Maps.SelectMany(m => m.DropItemGroups))
            .Concat(gameConfiguration.Monsters.SelectMany(m => m.DropItemGroups))
            .Concat(gameConfiguration.Items.SelectMany(i => i.DropItems))
            .Distinct();

        foreach (var group in groups)
        {
            if (group.Description.Value is { } raw && LegacyVietnameseDropGroupReplacements.TryGetValue(raw, out var resourceSelector))
            {
                group.Description = LocalizedString.FromResource(resourceSelector);
            }
        }

        return ValueTask.CompletedTask;
    }
}
