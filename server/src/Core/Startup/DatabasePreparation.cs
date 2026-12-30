// <copyright file="DatabasePreparation.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.Persistence;
using HNMO.Persistence.Initialization;
using HNMO.Persistence.Initialization.Updates;
using Microsoft.Extensions.Logging;

/// <summary>Brings the database of a realm into the state which the servers need.</summary>
/// <param name="contextProvider">Knows the database.</param>
/// <param name="realm">The realm.</param>
/// <param name="options">What the host wants.</param>
/// <param name="initializations">The versions of the first data.</param>
/// <param name="updates">Installs updates of the data.</param>
/// <param name="logger">The logger.</param>
/// <param name="timeProvider">The clock; by default the one of the system.</param>
/// <param name="sharedRealmSchema">Optional initializer ensuring runtime raw-SQL tables after schema creation/update.</param>
public sealed class DatabasePreparation(
    IMigratableDatabaseContextProvider contextProvider,
    RealmProfile realm,
    StartupOptions options,
    IReadOnlyCollection<IDataInitializationPlugIn> initializations,
    DataUpdateService updates,
    ILogger<DatabasePreparation> logger,
    TimeProvider? timeProvider = null,
    ISharedRealmSchemaInitializer? sharedRealmSchema = null)
{
    /// <summary>The default number of game servers created on an automatic first start.</summary>
    public const byte NumberOfGameServers = 3;

    private readonly SetupService _setup = new(contextProvider);

    /// <summary>Gets the times between the checks whether the database can be reached.</summary>
    public static IReadOnlyList<TimeSpan> RetryDelays { get; } = [TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(8)];

    /// <summary>Makes, fills or updates the database, whatever it needs.</summary>
    /// <param name="cancellationToken">Ends the waiting for the database.</param>
    /// <returns>The task.</returns>
    /// <exception cref="StartupCancelledException">The program can't start with this database.</exception>
    public async Task PrepareAsync(CancellationToken cancellationToken = default)
    {
        // A mistake must be found before anything is deleted, also if the value doesn't count.
        var offset = options.PortOffset;
        if (offset != 0 && !options.IsDemo)
        {
            logger.LogWarning("HNMO_PORT_OFFSET is ignored, because it only counts together with -demo.");
            offset = 0;
        }

        // The data in memory is always new. In a database, it must be clear that there is none before something is written.
        // An interrupted restore has the data under another name, but it must not come back when the host wants a new database.
        var recreate = options.Reinitialize || options.IsDemo;
        await this.WaitForConnectionAsync(recreate ? null : contextProvider as IInterruptedRestoreRecovery, cancellationToken).ConfigureAwait(false);
        var exists = await contextProvider.DatabaseExistsAsync(cancellationToken).ConfigureAwait(false);
        if (exists && !recreate)
        {
            await this.UpdateSchemaAsync(cancellationToken).ConfigureAwait(false);
        }

        var isInstalled = exists && !recreate && await this.IsInstalledAsync(cancellationToken).ConfigureAwait(false);
        var decision = DatabaseInitializationDecision.Decide(exists, recreate, isInstalled);
        if (decision.ShouldInitializeData)
        {
            var recreateSchema = decision.RecreateSchema;
            if (exists && !recreate)
            {
                recreateSchema = await this.EnsureCanInitializeAsync(cancellationToken).ConfigureAwait(false);
            }

            await this.InitializeAsync(recreateSchema, realm.PortOffset + offset).ConfigureAwait(false);
            if (sharedRealmSchema is not null)
            {
                await sharedRealmSchema.EnsureSchemaAsync(realm.Season, cancellationToken).ConfigureAwait(false);
            }

            return;
        }

        await this.InstallDataUpdatesAsync().ConfigureAwait(false);
        await this.MovePortsAsync(realm.PortOffset).ConfigureAwait(false);
        if (sharedRealmSchema is not null)
        {
            await sharedRealmSchema.EnsureSchemaAsync(realm.Season, cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task RecoverAsync(IInterruptedRestoreRecovery recovery, CancellationToken cancellationToken)
    {
        try
        {
            await recovery.RecoverInterruptedRestoreAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (InterruptedRestoreException ex)
        {
            throw new StartupCancelledException(
                ex.Message + $" Nothing was made new. Close other programs which use these databases, make sure that the login owns them and may rename them, and start again. The reason: {ex.InnerException?.Message}"
                + Environment.NewLine
                + $"Một lần khôi phục cơ sở dữ liệu \"{ex.DatabaseName}\" đã bị gián đoạn. Dữ liệu đang nằm trong \"{ex.CopyName}\" và chưa lấy lại được. Chưa có gì được tạo mới. Hãy đóng các chương trình khác đang dùng các cơ sở dữ liệu này, kiểm tra tài khoản đăng nhập có quyền sở hữu và đổi tên chúng, rồi khởi động lại.");
        }
    }

    private async Task WaitForConnectionAsync(IInterruptedRestoreRecovery? recovery, CancellationToken cancellationToken)
    {
        for (var attempt = 0; !await CanConnectAsync().ConfigureAwait(false); attempt++)
        {
            if (attempt == RetryDelays.Count)
            {
                throw new StartupCancelledException($"The database can't be reached after {attempt + 1} attempts.");
            }

            logger.LogWarning("The database can't be reached yet. The next attempt is in {Delay}.", RetryDelays[attempt]);
            await Task.Delay(RetryDelays[attempt], timeProvider ?? TimeProvider.System, cancellationToken).ConfigureAwait(false);
        }

        async Task<bool> CanConnectAsync()
        {
            if (!await contextProvider.CanConnectToDatabaseAsync(cancellationToken).ConfigureAwait(false))
            {
                return false;
            }

            if (recovery is not null)
            {
                await RecoverAsync(recovery, cancellationToken).ConfigureAwait(false);
            }

            return true;
        }
    }

    private async Task UpdateSchemaAsync(CancellationToken cancellationToken)
    {
        if (await contextProvider.ShouldDoAutoSchemaUpdateAsync(cancellationToken).ConfigureAwait(false))
        {
            try
            {
                await this._setup.InstallUpdatesAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (UnknownDatabaseException ex)
            {
                throw new StartupCancelledException(
                    ex.Message + " Only empty databases, Core baseline databases, and supported 1.0.9 databases can be opened. Choose another database, or start with an empty one."
                    + Environment.NewLine
                    + $"Cơ sở dữ liệu \"{ex.DatabaseName}\" đã có bảng, nhưng không phải do chương trình này tạo ra hoặc thuộc phiên bản cũ không được hỗ trợ. Chưa có gì thay đổi. Hãy chọn cơ sở dữ liệu khác, hoặc bắt đầu với một cơ sở dữ liệu trống.");
            }
        }
        else if (!await contextProvider.IsDatabaseUpToDateAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new StartupCancelledException(
                "The database needs an update, but automatic updates (AutoUpdateSchema) are off in the system settings. Nothing was changed. Make a backup, switch them on and start again."
                + Environment.NewLine
                + "Cơ sở dữ liệu cần được cập nhật, nhưng tự động cập nhật (AutoUpdateSchema) đang tắt trong cài đặt hệ thống. Chưa có gì thay đổi. Hãy sao lưu, bật lại rồi khởi động lại.");
        }
    }

    private async Task<bool> IsInstalledAsync(CancellationToken cancellationToken)
        => await this._setup.GetDataInitializationStateAsync(cancellationToken).ConfigureAwait(false) switch
        {
            DataInitializationState.Initialized => true,
            DataInitializationState.NotInitialized => false,
            _ => throw new StartupCancelledException("It couldn't be found out whether the database has data. Nothing was changed."),
        };

    /// <summary>Distinguishes an empty database, an interrupted first start with zero accounts (safe to rebuild), and populated/corrupt databases that must not be overwritten.</summary>
    private async Task<bool> EnsureCanInitializeAsync(CancellationToken cancellationToken)
    {
        using var configContext = contextProvider.CreateNewConfigurationContext();
        var hasGameConfiguration = await configContext.GetDefaultGameConfigurationIdAsync(cancellationToken).ConfigureAwait(false) is not null;
        var hasPartialRows = (await configContext.GetAsync<GameServerConfiguration>(cancellationToken).ConfigureAwait(false)).Any()
            || (await configContext.GetAsync<GameClientDefinition>(cancellationToken).ConfigureAwait(false)).Any();

        if (!hasGameConfiguration)
        {
            if (hasPartialRows)
            {
                throw new StartupCancelledException(
                    "The database has rows of a game, but its table GameConfiguration is empty. Nothing was changed. Restore a backup, or choose an empty database."
                    + Environment.NewLine
                    + "Cơ sở dữ liệu có dữ liệu của trò chơi, nhưng bảng GameConfiguration trống. Chưa có gì thay đổi. Hãy khôi phục một bản sao lưu, hoặc chọn một cơ sở dữ liệu trống.");
            }

            return false;
        }

        using var ownerContext = contextProvider.CreateNewContext();
        if ((await ownerContext.GetAsync<Account>(cancellationToken).ConfigureAwait(false)).Any())
        {
            throw new StartupCancelledException(
                "The database is missing ConfigurationUpdateState, but player accounts already exist. Nothing was changed. Restore a backup or repair ConfigurationUpdateState before starting again."
                + Environment.NewLine
                + "Cơ sở dữ liệu thiếu trạng thái khởi tạo ConfigurationUpdateState, nhưng đã có tài khoản người chơi. Chưa có gì thay đổi. Hãy khôi phục bản sao lưu hoặc sửa bảng ConfigurationUpdateState trước khi khởi động lại.");
        }

        logger.LogWarning("Incomplete initial data detected (missing ConfigurationUpdateState, 0 accounts). Rebuilding initial world data.");
        return true;
    }

    private async Task InitializeAsync(bool recreate, int offset)
    {
        var version = options.DataVersion ?? realm.DefaultDataVersion;
        var initialization = initializations.FirstOrDefault(x => string.Equals(x.Key, version, StringComparison.OrdinalIgnoreCase))
            ?? throw new StartupCancelledException($"There is no version \"{version}\". There are: {string.Join(", ", initializations.Select(x => x.Key))}.");
        if (initialization is ISocialTestAccounts social)
        {
            social.CreateSocialTestAccounts = options.CreateSocialTestAccounts;
        }

        logger.LogInformation("The first data of the version {Version} is written.", initialization.Key);
        if (recreate)
        {
            await this._setup.CreateDatabaseAsync(WriteAsync).ConfigureAwait(false);
        }
        else
        {
            await WriteAsync().ConfigureAwait(false);
        }

        async Task WriteAsync()
        {
            await initialization.CreateInitialDataAsync(NumberOfGameServers, options.CreateTestAccounts).ConfigureAwait(false);
            await this.MovePortsAsync(offset).ConfigureAwait(false);
        }
    }

    private async Task InstallDataUpdatesAsync()
    {
        var pending = await updates.DetermineMandatoryUpdatesAsync().ConfigureAwait(false);
        if (pending.Count > 0)
        {
            await updates.ApplyUpdatesAsync(pending, new Progress<(Guid CurrentUpdatingKey, bool IsCompleted)>()).ConfigureAwait(false);
            logger.LogInformation("{Count} updates of the data were installed, and {Blocked} couldn't be.", pending.Count - updates.BlockedUpdates.Count, updates.BlockedUpdates.Count);
        }
    }

    private async Task MovePortsAsync(int offset)
    {
        if (await ServerPorts.MoveOnceAsync(contextProvider, offset).ConfigureAwait(false))
        {
            logger.LogInformation("The ports of this realm were moved by {Offset}.", offset);
        }
    }
}
