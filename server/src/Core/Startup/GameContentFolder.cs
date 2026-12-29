// <copyright file="GameContentFolder.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

using System.IO;
using System.Security.Cryptography;
using HNMO.Persistence.Initialization;
using HNMO.Persistence.Initialization.RealmData;
using HNMO.Persistence.Initialization.Tables;

/// <summary>Has the content of new databases in files, which aren't part of this repository.</summary>
/// <param name="path">The folder. It has a folder for each realm, and the folder <c>clients</c> with the serials of the clients.</param>
public sealed class GameContentFolder(string path)
{
    /// <summary>Gets the content of a realm. When <c>manifest.json</c> is present, the bundle is verified via <see cref="RealmDataSourceVerifier"/>.</summary>
    /// <param name="season">The key of the realm.</param>
    /// <returns>The content.</returns>
    public IGameContent GetContent(string season)
    {
        var folder = Path.Combine(path, season);
        var manifestPath = Path.Combine(folder, RealmDataManifestSerializer.DefaultFileName);
        if (File.Exists(manifestPath))
        {
            var source = new DirectoryRealmDataSource(folder);
            var errors = new RealmDataSourceVerifier().Verify(source);
            if (errors.Count > 0)
            {
                throw new StartupCancelledException($"The realm data bundle in {folder} failed verification: {string.Join("; ", errors)}");
            }

            return TableGameContent.FromRealmDataSource(source, this.GetClientSerial);
        }

        return new TableGameContent(ReadTable, this.GetClientSerial, new TerrainFiles(ReadTable));

        byte[]? ReadTable(string name)
        {
            if (!Directory.Exists(folder))
            {
                throw new StartupCancelledException($"There is no content for a new database: the folder {folder} is missing.");
            }

            var file = Path.Combine(folder, name);
            return File.Exists(file) ? File.ReadAllBytes(file) : null;
        }
    }

    private byte[] GetClientSerial(string hash)
    {
        var file = Path.Combine(path, "clients", $"{hash}.bin");
        var result = File.Exists(file) ? File.ReadAllBytes(file) : throw new StartupCancelledException($"The serial of a client is missing: {file}.");
        return Convert.ToHexStringLower(SHA256.HashData(result)) == hash ? result : throw new StartupCancelledException($"The serial of a client is wrong: {file}.");
    }
}
