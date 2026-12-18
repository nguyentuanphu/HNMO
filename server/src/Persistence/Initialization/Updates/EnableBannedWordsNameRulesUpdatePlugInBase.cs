// <copyright file="EnableBannedWordsNameRulesUpdatePlugInBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Text.Json;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns.BannedWords;
using HNMO.PlugIns;

/// <summary>
/// One-time 1.0.8 migration enabling <see cref="BannedWordsPlugIn"/> with reserved-name rules once per database.
/// Once <see cref="BannedWordsConfiguration.Migrated"/> is <c>true</c>, later host opt-outs are preserved.
/// </summary>
public abstract class EnableBannedWordsNameRulesUpdatePlugInBase : UpdatePlugInBase
{
    /// <inheritdoc />
    public override string Name => HNMO.Persistence.Initialization.Properties.PlugInResources.EnableBannedWordsNameRulesUpdatePlugIn_Name;

    /// <inheritdoc />
    public override string Description => HNMO.Persistence.Initialization.Properties.PlugInResources.EnableBannedWordsNameRulesUpdatePlugIn_Description;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 17, 12, 0, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    protected override async ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        var plugInId = typeof(BannedWordsPlugIn).GUID;
        var row = gameConfiguration.PlugInConfigurations.FirstOrDefault(p => p.TypeId == plugInId);
        if (row is null)
        {
            row = (await context.GetAsync<PlugInConfiguration>().ConfigureAwait(false))
                .FirstOrDefault(p => p.TypeId == plugInId);
        }

        if (row is null)
        {
            row = context.CreateNew<PlugInConfiguration>();
            row.TypeId = plugInId;
            row.IsActive = true;
            row.CustomConfiguration = JsonSerializer.Serialize(new BannedWordsConfiguration
            {
                Migrated = true,
                MigrationNoticeDismissed = false,
            });
            gameConfiguration.PlugInConfigurations.Add(row);
            return;
        }

        BannedWordsPlugIn.ApplyOneTimeMigration(row);
    }
}
