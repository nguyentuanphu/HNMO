// <copyright file="SetupService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using System.Threading;
using HNMO.DataModel.Configuration;

/// <summary>Creates, restores and updates the database, and tells the others about it (section 4.4).</summary>
/// <param name="contextProvider">The provider of the contexts, which also knows the database.</param>
/// <remarks>Unconfirmed: the signatures. The spec has only the names. Left out: <c>GetCurrentGameClientVersionAsync</c>, for which there is no rule.</remarks>
public class SetupService(IMigratableDatabaseContextProvider contextProvider)
{
    private static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(3);

    /// <summary>Occurs before the database is created or restored.</summary>
    public event EventHandler? DatabaseInitializing;

    /// <summary>Occurs when the database was created or restored. One subscriber waits for the other, in the order in which they came.</summary>
    /// <remarks>Unconfirmed: if one of them throws, the ones after it aren't called, and the caller gets the error.</remarks>
    public event Func<Task>? DatabaseInitialized;

    /// <summary>Gets a value indicating whether the database can be reached. It waits up to three seconds for that.</summary>
    /// <remarks>Unconfirmed: that it's an error if there is no answer or the check fails.</remarks>
    public bool CanConnectToDatabase => Check(contextProvider.CanConnectToDatabaseAsync);

    /// <summary>Gets a value indicating whether the database exists. It waits up to three seconds for that, and no answer means no.</summary>
    /// <remarks>Unconfirmed: that errors other than <see cref="DatabaseCheckFailedException"/> are handed on.</remarks>
    public bool IsInstalled
    {
        get
        {
            try
            {
                return Check(contextProvider.DatabaseExistsAsync);
            }
            catch (Exception exception) when (exception is DatabaseCheckFailedException or OperationCanceledException)
            {
                return false;
            }
        }
    }

    /// <summary>Gets a value indicating whether the database needs updates. It waits up to three seconds for that.</summary>
    /// <remarks>Unconfirmed: that it's an error if there is no answer or the check fails.</remarks>
    public bool IsUpdateRequired => !Check(contextProvider.IsDatabaseUpToDateAsync);

    /// <summary>Installs the updates of the database.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    public Task InstallUpdatesAsync(CancellationToken cancellationToken = default) => contextProvider.ApplyAllPendingUpdatesAsync(cancellationToken);

    /// <summary>Makes the database anew.</summary>
    /// <param name="initializeData">Writes the first data.</param>
    /// <returns>The task.</returns>
    /// <remarks>Unconfirmed: if the first data can't be written, nobody hears that the database is there.</remarks>
    public async Task CreateDatabaseAsync(Func<Task> initializeData)
    {
        this.DatabaseInitializing?.Invoke(this, EventArgs.Empty);
        using (await contextProvider.ReCreateDatabaseAsync().ConfigureAwait(false))
        {
            await initializeData().ConfigureAwait(false);
        }

        await this.OnDatabaseInitializedAsync().ConfigureAwait(false);
    }

    /// <summary>Restores the database.</summary>
    /// <param name="restore">Restores the data.</param>
    /// <returns>The task.</returns>
    /// <remarks>Unconfirmed: if it fails, the cache stays as it is.</remarks>
    public async Task RestoreDatabaseAsync(Func<Task> restore)
    {
        this.DatabaseInitializing?.Invoke(this, EventArgs.Empty);
        if (contextProvider is IInterruptedRestoreRecovery recovery)
        {
            await recovery.RecoverInterruptedRestoreAsync().ConfigureAwait(false);
            try
            {
                await restore().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                try
                {
                    await recovery.RecoverInterruptedRestoreAsync().ConfigureAwait(false);
                }
                catch (Exception recoveryEx)
                {
                    throw new AggregateException(ex, recoveryEx);
                }

                throw;
            }
        }
        else
        {
            await restore().ConfigureAwait(false);
        }

        contextProvider.ResetCache();
        await this.OnDatabaseInitializedAsync().ConfigureAwait(false);
    }

    /// <summary>Determines whether the first data is in the database.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>true</c>, if it's known that it is there.</returns>
    public async Task<bool> IsDataInitializedAsync(CancellationToken cancellationToken = default)
        => await this.GetDataInitializationStateAsync(cancellationToken).ConfigureAwait(false) == DataInitializationState.Initialized;

    /// <summary>Gets the state of the first data. It never throws.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The state.</returns>
    public async Task<DataInitializationState> GetDataInitializationStateAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            using var context = contextProvider.CreateNewConfigurationContext();
            if (await context.GetDefaultGameConfigurationIdAsync(cancellationToken).ConfigureAwait(false) is null)
            {
                return DataInitializationState.NotInitialized;
            }

            return (await context.GetAsync<ConfigurationUpdateState>(cancellationToken).ConfigureAwait(false)).Any()
                ? DataInitializationState.Initialized
                : DataInitializationState.NotInitialized;
        }
        catch (Exception)
        {
            return DataInitializationState.Unknown;
        }
    }

    private static bool Check(Func<CancellationToken, Task<bool>> check)
    {
        using var timeout = new CancellationTokenSource(CheckTimeout);
#pragma warning disable VSTHRD002 // The callers can't wait in another way (section 4.4). The check runs on another thread, so that it can't wait for this one.
        return Task.Run(() => check(timeout.Token)).WaitAsync(timeout.Token).GetAwaiter().GetResult();
#pragma warning restore VSTHRD002
    }

    private async Task OnDatabaseInitializedAsync()
    {
        foreach (var subscriber in Delegate.EnumerateInvocationList(this.DatabaseInitialized))
        {
            await subscriber().ConfigureAwait(false);
        }
    }
}
