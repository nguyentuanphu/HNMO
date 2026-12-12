// <copyright file="RemoveDefaultTestAccountsUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration;
using HNMO.PlugIns;

/// <summary>
/// One-time mandatory security update (K0): deletes seeded test accounts whose password still matches their login name,
/// and strips GM rights from any seeded test account whose password was changed.
/// </summary>
[PlugIn]
[Display(Name = PlugInName, Description = PlugInDescription)]
[Guid("8D4E2B91-6C34-4F18-9A15-3B7D9E4C1022")]
public class RemoveDefaultTestAccountsUpdatePlugIn : UpdatePlugInBase, IUpdatePreflight
{
    /// <summary>The plug-in name.</summary>
    internal const string PlugInName = "Remove default seeded test accounts";

    /// <summary>The plug-in description.</summary>
    internal const string PlugInDescription = "Deletes seeded test accounts with unchanged default passwords and strips GM rights from modified ones for host review.";

    private bool _ranInPreflight;

    /// <inheritdoc />
    public override string Name => PlugInName;

    /// <inheritdoc />
    public override string Description => PlugInDescription;

    /// <inheritdoc />
    public override string DataInitializationKey => VersionSeasonSix.DataInitialization.Id;

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 11, 0, 0, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    public async ValueTask PreflightAsync(IPersistenceContextProvider contextProvider, GameConfiguration gameConfiguration)
    {
        // Account / Character / ItemStorage loading requires a player context so EF Core reuses GameConfiguration's
        // cached ItemDefinitions instead of double-tracking them.
        using var playerContext = contextProvider.CreateNewPlayerContext(gameConfiguration);
        var result = await TestAccountsCleanup.CleanupAsync(playerContext).ConfigureAwait(false);
        await playerContext.SaveChangesAsync().ConfigureAwait(false);
        TestAccountsCleanup.PersistReviewNotices(result.ChangedPasswordAccounts);
        await TestAccountsCleanup.WriteAuditEntriesAsync(result.Deleted).ConfigureAwait(false);
        this._ranInPreflight = true;
    }

    /// <inheritdoc />
    protected override async ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        if (this._ranInPreflight)
        {
            return;
        }

        var result = await TestAccountsCleanup.CleanupAsync(context).ConfigureAwait(false);
        TestAccountsCleanup.PersistReviewNotices(result.ChangedPasswordAccounts);
        await TestAccountsCleanup.WriteAuditEntriesAsync(result.Deleted).ConfigureAwait(false);
    }
}
