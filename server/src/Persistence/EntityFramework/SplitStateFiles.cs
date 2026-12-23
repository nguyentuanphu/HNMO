// <copyright file="SplitStateFiles.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using HNMO.Interfaces;
using Npgsql;

/// <summary>
/// The files of Season 6.3 in the <c>save</c> folder on the way into its own database and back: <c>save/hnmo-state.json</c> and
/// <c>save/hnmo-worlds.json</c> belong to the shared programs in the new mode, <c>save/s6/…</c> to Season 6.3.
/// </summary>
internal static class SplitStateFiles
{
    /// <summary>The files, as they were at the move, to tell later who changed what.</summary>
    private const string MovedFolder = "moved";

    /// <summary>The ending of a file which is ready to be put in place once the database is back.</summary>
    private const string ReturningEnding = ".returning";

    private const string StateFile = "hnmo-state.json";

    private const string WorldsFile = "hnmo-worlds.json";

    private const string SectionsKey = "sections";

    private static readonly string[] Files = [StateFile, WorldsFile];

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    /// <summary>Sets files of an earlier move aside, so that the current ones are copied.</summary>
    /// <param name="saveDirectory">The <c>save</c> folder.</param>
    /// <param name="nowUtc">The time.</param>
    public static void SetRealmFilesAside(string saveDirectory, DateTime nowUtc)
    {
        var realm = RealmFolder(saveDirectory);
        var aside = Path.Combine(realm, "old-" + nowUtc.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture));
        foreach (var file in Files.Select(f => Path.Combine(realm, f)).Where(File.Exists))
        {
            Directory.CreateDirectory(aside);
            File.Move(file, Path.Combine(aside, Path.GetFileName(file)), overwrite: true);
        }
    }

    /// <summary>Remembers the files as they are at the move.</summary>
    /// <param name="saveDirectory">The <c>save</c> folder.</param>
    public static void RememberMovedFiles(string saveDirectory)
    {
        var folder = Path.Combine(RealmFolder(saveDirectory), MovedFolder);
        foreach (var file in Files)
        {
            var source = Path.Combine(saveDirectory, file);
            var target = Path.Combine(folder, file);
            if (File.Exists(source))
            {
                Directory.CreateDirectory(folder);
                File.Copy(source, target, overwrite: true);
            }
            else if (File.Exists(target))
            {
                File.Delete(target);
            }
        }
    }

    /// <summary>Writes the files for the time after the way back next to the current ones.</summary>
    /// <param name="saveDirectory">The <c>save</c> folder.</param>
    public static void PrepareReturn(string saveDirectory)
    {
        foreach (var file in Files)
        {
            var sharedPath = Path.Combine(saveDirectory, file);
            var realmPath = Path.Combine(RealmFolder(saveDirectory), file);
            var content = File.Exists(realmPath)
                ? Merge(file, ReadObject(sharedPath), ReadObject(realmPath)!, ReadObject(Path.Combine(RealmFolder(saveDirectory), MovedFolder, file)))
                : null;
            if (content is null)
            {
                File.Delete(sharedPath + ReturningEnding);
                continue;
            }

            File.WriteAllText(sharedPath + ReturningEnding, content.ToJsonString(JsonOptions), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }
    }

    /// <summary>Puts the prepared files in place if the database is back, and throws them away if it isn't.</summary>
    /// <param name="sharedConnectionString">The connection string of the shared database.</param>
    /// <param name="saveDirectory">The <c>save</c> folder.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    public static async Task FinishReturnAsync(string sharedConnectionString, string saveDirectory, CancellationToken cancellationToken)
    {
        var prepared = Files.Select(f => Path.Combine(saveDirectory, f)).Where(static f => File.Exists(f + ReturningEnding)).ToList();
        if (prepared.Count == 0)
        {
            return;
        }

        string? status;
        await using (var conn = new NpgsqlConnection(SplitSeasonSixMigrator.ToUnpooledConnectionString(sharedConnectionString)))
        {
            await conn.OpenAsync(cancellationToken).ConfigureAwait(false);
            status = await SplitSeasonSixMigrator.ReadMarkerStatusAsync(conn, cancellationToken).ConfigureAwait(false);
        }

        var isBack = string.Equals(status, SplitSeasonSixMigrator.StatusRolledBack, StringComparison.Ordinal);
        var aside = Path.Combine(RealmFolder(saveDirectory), "shared-" + DateTime.UtcNow.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture));
        foreach (var file in prepared)
        {
            if (!isBack)
            {
                File.Delete(file + ReturningEnding);
                continue;
            }

            if (File.Exists(file))
            {
                Directory.CreateDirectory(aside);
                File.Copy(file, Path.Combine(aside, Path.GetFileName(file)), overwrite: true);
            }

            File.Move(file + ReturningEnding, file, overwrite: true);
        }

        if (isBack)
        {
            SetRealmFilesAside(saveDirectory, DateTime.UtcNow);
        }
    }

    /// <summary>
    /// Merges the two files section by section: Season 6.3's section wins, unless Season 6.3 didn't change it since the
    /// move; then the one of the shared programs stays.
    /// </summary>
    internal static JsonObject Merge(string file, JsonObject? shared, JsonObject realm, JsonObject? moved)
    {
        if (shared is null)
        {
            return realm;
        }

        if (!string.Equals(file, StateFile, StringComparison.Ordinal))
        {
            return JsonNode.DeepEquals(realm, moved) ? shared : realm;
        }

        var result = (JsonObject)shared.DeepClone();
        MergeInto(result, realm, moved, SectionsKey);
        if (realm[SectionsKey] is JsonObject realmSections)
        {
            if (result[SectionsKey] is not JsonObject sections)
            {
                result[SectionsKey] = sections = new JsonObject();
            }

            // What the Shared Host owns, like the website's mail settings, stays as it was set there.
            var own = sections.Where(static s => HnmoStateOwnership.IsSharedSection(s.Key)).Select(static s => (s.Key, Value: s.Value?.DeepClone())).ToList();
            MergeInto(sections, realmSections, moved?[SectionsKey] as JsonObject, null);
            foreach (var (key, value) in own)
            {
                sections[key] = value;
            }
        }

        return result;
    }

    private static void MergeInto(JsonObject target, JsonObject realm, JsonObject? moved, string? except)
    {
        foreach (var (key, value) in realm)
        {
            if (key != except && !(moved is not null && moved.TryGetPropertyValue(key, out var before) && JsonNode.DeepEquals(before, value)))
            {
                target[key] = value?.DeepClone();
            }
        }

        // A section which Season 6.3 had at the move and removed since.
        foreach (var (key, before) in moved ?? [])
        {
            if (key != except && !realm.ContainsKey(key) && target.TryGetPropertyValue(key, out var now) && JsonNode.DeepEquals(before, now) && key != "s9Events")
            {
                target.Remove(key);
            }
        }
    }

    private static string RealmFolder(string saveDirectory) => Path.Combine(saveDirectory, HnmoSeasonInstance.SeasonSix);

    private static JsonObject? ReadObject(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        return JsonNode.Parse(File.ReadAllText(path, Encoding.UTF8)) as JsonObject
            ?? throw new InvalidDataException($"Expected a JSON object in '{path}'.");
    }
}
