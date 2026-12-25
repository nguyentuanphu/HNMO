// <copyright file="LoginRenameCommand.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

using System.Threading;
using HNMO.GameLogic.PlugIns;
using HNMO.Interfaces;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.EntityFramework.LoginNames;
using Microsoft.Extensions.Logging;

/// <summary>
/// Carries out the changes of login names which wait, as the only task of this process
/// (<see cref="LoginNameRun.Argument"/>). The launcher starts it before any season opens.
/// </summary>
internal static class LoginRenameCommand
{
    /// <summary>The exit code when the seasons may open.</summary>
    internal const int Succeeded = 0;

    /// <summary>The exit code when an account has two names, so that no season may open.</summary>
    internal const int Unfinished = 1;

    /// <summary>Tells whether the arguments ask for it.</summary>
    /// <param name="args">The arguments.</param>
    /// <returns><c>true</c>, if they do.</returns>
    internal static bool IsAskedFor(IReadOnlyCollection<string> args) => args.Contains(LoginNameRun.Argument, StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets the name of the backup which the launcher made before.</summary>
    /// <param name="args">The arguments.</param>
    /// <returns>The name, or <c>null</c>, when there is no backup.</returns>
    internal static string? FindBackup(IReadOnlyCollection<string> args)
        => args.FirstOrDefault(static a => a.StartsWith(LoginNameRun.BackupArgument, StringComparison.OrdinalIgnoreCase))?[LoginNameRun.BackupArgument.Length..].Trim() is { Length: > 0 } name
            ? name
            : null;

    /// <summary>Carries them out.</summary>
    /// <param name="args">The arguments.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The exit code.</returns>
    internal static async Task<int> RunAsync(IReadOnlyCollection<string> args, CancellationToken cancellationToken)
    {
        using var loggerFactory = LoggerFactory.Create(static builder => builder.AddSimpleConsole(static o => o.SingleLine = true));
        var logger = loggerFactory.CreateLogger(nameof(LoginNameRun));
        await new ConfigFileDatabaseConnectionStringProvider().InitializeAsync(cancellationToken).ConfigureAwait(false);
        return await CreateRun(logger).RunAsync(FindBackup(args), cancellationToken).ConfigureAwait(false) ? Succeeded : Unfinished;
    }

    /// <summary>Creates what checks and changes login names in the databases and files of this package.</summary>
    /// <param name="logger">The logger.</param>
    /// <returns>It.</returns>
    /// <exception cref="InvalidOperationException">No database is configured.</exception>
    internal static LoginNameRun CreateRun(ILogger logger)
        => new(
            ConnectionConfigurator.SharedDatabaseConnectionString(
                PersistenceContextProvider.ResolveConnectionString() is { Length: > 0 } own ? own : throw new InvalidOperationException("No database is configured."),
                hostSetsPoolSize: true),
            HnmoSaveFolder.Default.Directory,
            Environment.GetEnvironmentVariable(HostSettingsStore.EnvironmentVariableName) is { Length: > 0 } settings ? settings : HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory),
            logger);
}
