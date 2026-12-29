// <copyright file="Chunk5BackupClassificationTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Tests;

using System.IO;
using System.IO.Compression;

/// <summary>Tests backup classification distinguishing player-data, config-only, and empty archives.</summary>
[TestFixture]
internal sealed class Chunk5BackupClassificationTests
{
    /// <summary>Classifies player-data, config-only, empty, and invalid streams and restores stream position.</summary>
    [Test]
    public void ClassifyBackupDistinguishesPlayerDataConfigOnlyAndEmpty()
    {
        using var playerData = CreateZip("GameConfiguration_1.json", "Account_2.json");
        playerData.Position = 0;
        Assert.That(BackupService.ClassifyBackup(playerData), Is.EqualTo(BackupContentKind.PlayerData));
        Assert.That(BackupService.ContainsPlayerData(playerData), Is.True);
        Assert.That(playerData.Position, Is.Zero);

        using var configOnly = CreateZip("AdminUser_1.json", "GameConfiguration_2.json");
        configOnly.Position = 0;
        Assert.That(BackupService.ClassifyBackup(configOnly), Is.EqualTo(BackupContentKind.ConfigOnly));
        Assert.That(BackupService.ContainsPlayerData(configOnly), Is.False);
        Assert.That(configOnly.Position, Is.Zero);

        using var emptyZip = CreateZip("Other_1.json");
        emptyZip.Position = 0;
        Assert.That(BackupService.ClassifyBackup(emptyZip), Is.EqualTo(BackupContentKind.Empty));
        Assert.That(BackupService.ContainsPlayerData(emptyZip), Is.False);
        Assert.That(emptyZip.Position, Is.Zero);

        using var corrupt = new MemoryStream([1, 2, 3, 4, 5]);
        Assert.That(BackupService.ClassifyBackup(corrupt), Is.EqualTo(BackupContentKind.Empty));
        Assert.That(BackupService.ContainsPlayerData(corrupt), Is.False);
        Assert.That(corrupt.Position, Is.Zero);
    }

    private static MemoryStream CreateZip(params string[] entryNames)
    {
        var ms = new MemoryStream();
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var name in entryNames)
            {
                using var writer = new StreamWriter(archive.CreateEntry(name).Open());
                writer.Write("{}");
            }
        }

        return ms;
    }
}
