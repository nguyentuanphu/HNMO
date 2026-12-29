// <copyright file="BackupService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using System.Collections;
using System.IO;
using System.IO.Compression;
using System.Threading;
using HNMO.DataModel.Configuration.Quests;
using HNMO.Persistence.AdminAuth;
using HNMO.Persistence.Json;

/// <summary>Writes each stored object as JSON into an entry of a ZIP archive (section 3.6).</summary>
/// <param name="contextProvider">The provider of the contexts.</param>
/// <param name="adminUsers">The users of the administration.</param>
/// <remarks>
/// All entries share their references. So an object which is a part of an earlier entry is only mentioned in the later ones.
/// The backup has all fields of the administrators, also the ones for the login. So it must be kept as safe as the database.
/// Two objects with the same identifier are one for the references, also if they have different types. Only the first one is written whole.
/// </remarks>
public class BackupService(IPersistenceContextProvider contextProvider, IAdminUserRepository adminUsers) : IBackupService
{
    private const string AdminUserPrefix = "AdminUser_";

    /// <summary>The stored types in the order in which they need each other.</summary>
    private static readonly StoredType[] StoredTypes =
    [
        Create<BasicModel.GameConfiguration>(),
        Create<BasicModel.SystemConfiguration>(),
        Create<BasicModel.ChatServerDefinition>(),
        Create<BasicModel.ConnectServerDefinition>(),
        Create<BasicModel.GameServerDefinition>(),
        Create<BasicModel.ConfigurationUpdate>(),
        Create<BasicModel.ConfigurationUpdateState>(),
        Create<BasicModel.Account>(true),
        Create<BasicModel.GensMember>(true),
        Create<BasicModel.GensAbuse>(true),
        Create<BasicModel.CastleSiegeData>(),
        Create<BasicModel.CrywolfData>(),
    ];

    /// <summary>Determines whether the archive contains player account entries (<c>Account_</c>).</summary>
    /// <param name="inputStream">The seekable archive stream. Its position is restored on return.</param>
    /// <returns><c>true</c> if at least one <c>Account_</c> entry is present; otherwise <c>false</c>.</returns>
    public static bool ContainsPlayerData(Stream inputStream)
        => ClassifyBackup(inputStream) == BackupContentKind.PlayerData;

    /// <summary>Classifies a backup archive as empty, config-only, or containing player data.</summary>
    /// <param name="inputStream">The seekable archive stream. Its position is restored on return.</param>
    /// <returns>The <see cref="BackupContentKind"/> classification.</returns>
    public static BackupContentKind ClassifyBackup(Stream inputStream)
    {
        ArgumentNullException.ThrowIfNull(inputStream);
        var position = inputStream.Position;
        try
        {
            using var archive = new ZipArchive(inputStream, ZipArchiveMode.Read, true);
            if (FindEntries(archive, "Account_").Any())
            {
                return BackupContentKind.PlayerData;
            }

            return StoredTypes.Select(x => x.Prefix).Prepend(AdminUserPrefix).Any(x => FindEntries(archive, x).Any())
                ? BackupContentKind.ConfigOnly
                : BackupContentKind.Empty;
        }
        catch (InvalidDataException)
        {
            return BackupContentKind.Empty;
        }
        finally
        {
            inputStream.Position = position;
        }
    }

    /// <inheritdoc />
    /// <remarks>Unconfirmed: that one context for everything is enough. After an error, the stream has an archive with a part of the data.</remarks>
    public async Task CreateBackupAsync(Stream outputStream, BackupOptions options, CancellationToken cancellationToken = default)
    {
        var references = new IdReferenceHandler();
        using var archive = new ZipArchive(outputStream, ZipArchiveMode.Create, true);
        await WriteAsync(archive, AdminUserPrefix, await adminUsers.GetAllAsync(cancellationToken).ConfigureAwait(false), references, cancellationToken).ConfigureAwait(false);
        using var context = contextProvider.CreateNewContext();
        foreach (var type in StoredTypes.Where(x => options.IncludeAccounts || !x.IsOfAccounts))
        {
            await WriteAsync(archive, type.Prefix, await context.GetAsync(type.Type, cancellationToken).ConfigureAwait(false), references, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    /// <remarks>
    /// Unconfirmed: how the objects get into the store, that each of them is saved alone, and the error if the store refuses one.
    /// What was restored before an error stays. An object which is in the store already stays as it is, if the store is the one in memory.
    /// Each entry whose name begins with one of the prefixes is read, whatever comes after it. An archive without such entries is no error.
    /// </remarks>
    public virtual async Task RestoreBackupAsync(Stream inputStream, CancellationToken cancellationToken = default)
    {
        var references = new IdReferenceHandler();
        using var archive = new ZipArchive(inputStream, ZipArchiveMode.Read, true);
        foreach (var entry in FindEntries(archive, AdminUserPrefix))
        {
            await adminUsers.AddAsync((AdminUser)await ReadAsync(entry, ObjectJsonExtensions.FromJson<AdminUser>, references, cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
        }

        using var context = contextProvider.CreateNewContext();
        foreach (var type in StoredTypes)
        {
            foreach (var entry in FindEntries(archive, type.Prefix))
            {
                var item = await ReadAsync(entry, type.Read, references, cancellationToken).ConfigureAwait(false);
                if (item is BasicModel.GameConfiguration configuration)
                {
                    QuestDefinitionValidation.Validate(configuration);
                }

                context.Attach(item);
                if (!await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false))
                {
                    throw new InvalidOperationException($"The entry {entry.FullName} couldn't be saved.");
                }
            }
        }
    }

    /// <inheritdoc />
    public bool ContainsRestorableData(Stream inputStream)
        => ClassifyBackup(inputStream) != BackupContentKind.Empty;

    private static StoredType Create<T>(bool isOfAccounts = false)
        where T : class
        => new(typeof(T).Name + "_", typeof(T), isOfAccounts, ObjectJsonExtensions.FromJson<T>);

    private static IEnumerable<ZipArchiveEntry> FindEntries(ZipArchive archive, string prefix)
        => archive.Entries.Where(x => x.FullName.StartsWith(prefix, StringComparison.Ordinal));

    private static async Task WriteAsync(ZipArchive archive, string prefix, IEnumerable items, IdReferenceHandler references, CancellationToken cancellationToken)
    {
        foreach (var item in items)
        {
            var stream = await archive.CreateEntry($"{prefix}{item.GetId()}.json").OpenAsync(cancellationToken).ConfigureAwait(false);
            await using (stream.ConfigureAwait(false))
            {
                await item.ToJsonAsync(stream, references, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private static async Task<object> ReadAsync(ZipArchiveEntry entry, Func<Stream, IdReferenceHandler, object?> read, IdReferenceHandler references, CancellationToken cancellationToken)
    {
        using var content = new MemoryStream();
        var stream = await entry.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using (stream.ConfigureAwait(false))
        {
            await stream.CopyToAsync(content, cancellationToken).ConfigureAwait(false);
        }

        content.Position = 0;
        return read(content, references) ?? throw new InvalidDataException($"The entry {entry.FullName} has no object.");
    }

    private sealed record StoredType(string Prefix, Type Type, bool IsOfAccounts, Func<Stream, IdReferenceHandler, object?> Read);
}
