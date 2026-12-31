// <copyright file="UnifiedServerDataPakTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

using System;
using System.IO;
using System.Text;
using HNMO.Web;
using NUnit.Framework;

namespace HNMO.Launcher.Tests;

[TestFixture]
public sealed class UnifiedServerDataPakTests
{
    private string _tempDir = string.Empty;

    [SetUp]
    public void SetUp()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-unipak-{Guid.NewGuid():N}");
        Directory.CreateDirectory(this._tempDir);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(this._tempDir))
        {
            Directory.Delete(this._tempDir, recursive: true);
        }
    }

    [Test]
    public void Pack_DeduplicatesIdenticalS6AndS9Blobs_AndIsolatesLayers()
    {
        string baseData = Path.Combine(this._tempDir, "Data");
        string s9Data = Path.Combine(this._tempDir, "Data_S9");
        string serverRoot = Path.Combine(this._tempDir, "server-root");
        string appDir = Path.Combine(serverRoot, "app");
        string saveDir = Path.Combine(serverRoot, "save");
        Directory.CreateDirectory(Path.Combine(baseData, "World1"));
        Directory.CreateDirectory(Path.Combine(s9Data, "World1"));
        Directory.CreateDirectory(Path.Combine(s9Data, "World92"));
        Directory.CreateDirectory(appDir);
        Directory.CreateDirectory(saveDir);

        byte[] sharedPayload = Encoding.UTF8.GetBytes(new string('A', 4096));
        byte[] s9OnlyPayload = Encoding.UTF8.GetBytes("season9-exclusive-map-data");

        File.WriteAllBytes(Path.Combine(baseData, "World1", "Terrain1.att"), sharedPayload);
        File.WriteAllBytes(Path.Combine(s9Data, "World1", "Terrain1.att"), sharedPayload);
        File.WriteAllBytes(Path.Combine(s9Data, "World92", "Terrain92.att"), s9OnlyPayload);
        File.WriteAllBytes(Path.Combine(baseData, "Thumbs.db"), [1, 2, 3]);

        string outPak = Path.Combine(appDir, "data.pak");
        var build = UnifiedServerDataPak.Pack(baseData, s9Data, outPak);

        Assert.That(build.EntryCount, Is.EqualTo(3));
        Assert.That(build.UniqueBlobCount, Is.EqualTo(2));
        Assert.That(build.DedupSavedBytes, Is.EqualTo(sharedPayload.Length));
        Assert.That(File.Exists(outPak), Is.True);
        Assert.That(Directory.GetFiles(appDir, "*.pak").Length, Is.EqualTo(1));

        using (var pak = UnifiedServerDataPak.Open(outPak))
        {
            Assert.That(pak.VerifyIntegrity(), Is.True);
            Assert.That(pak.Contains(UnifiedServerDataPak.LayerBase, "world1/terrain1.att"), Is.True);
            Assert.That(pak.Contains(UnifiedServerDataPak.LayerBase, "world92/terrain92.att"), Is.False);
            Assert.That(pak.Contains(UnifiedServerDataPak.LayerS9, "world92/terrain92.att"), Is.True);
            Assert.That(pak.TryReadFile(UnifiedServerDataPak.LayerS9, "World92/Terrain92.att"), Is.EqualTo(s9OnlyPayload));
            Assert.That(pak.TryReadFile(UnifiedServerDataPak.LayerBase, "World1/Terrain1.att"), Is.EqualTo(sharedPayload));
        }

        // Tamper one payload byte near data region (byte 24) and confirm VerifyIntegrity detects corruption.
        byte[] bytes = File.ReadAllBytes(outPak);
        bytes[24] ^= 0xFF;
        File.WriteAllBytes(outPak, bytes);
        using var tampered = UnifiedServerDataPak.Open(outPak);
        Assert.That(tampered.VerifyIntegrity(), Is.False);
    }
}
