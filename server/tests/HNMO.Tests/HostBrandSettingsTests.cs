// <copyright file="HostBrandSettingsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Text;
using HNMO.Interfaces;
using NUnit.Framework;

/// <summary>
/// Failing-first tests for unified <see cref="HostBrandSettings"/>, S6.3 brand migration,
/// logo upload security/resize/metadata stripping, and backup/restore preservation.
/// </summary>
[TestFixture]
public class HostBrandSettingsTests
{
    private string _tempDir = null!;
    private string? _previousKeyFileOverride;
    private bool _previousIgnoreEnv;

    /// <summary>Creates an isolated temp workspace per test.</summary>
    [SetUp]
    public void SetUp()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), "hnmo-brand-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._tempDir);
        this._previousKeyFileOverride = BackupCrypto.KeyFilePathOverrideForTests;
        this._previousIgnoreEnv = BackupCrypto.IgnoreEnvForTests;
        BackupCrypto.KeyFilePathOverrideForTests = Path.Combine(this._tempDir, "backup-key");
        BackupCrypto.IgnoreEnvForTests = true;
    }

    /// <summary>Deletes the isolated temp workspace.</summary>
    [TearDown]
    public void TearDown()
    {
        BackupCrypto.KeyFilePathOverrideForTests = this._previousKeyFileOverride;
        BackupCrypto.IgnoreEnvForTests = this._previousIgnoreEnv;
        if (Directory.Exists(this._tempDir))
        {
            Directory.Delete(this._tempDir, recursive: true);
        }
    }

    /// <summary>Shared host brand and classic toggle round-trip atomically via <see cref="HostSettingsStore"/>.</summary>
    [Test]
    public void HostBrandSettings_RoundTripsInHostSettingsStore()
    {
        var path = Path.Combine(this._tempDir, "save", "hnmo-settings.json");
        var settings = new HostSettings
        {
            PublicAddress = "play.dragonmu.example",
            ClassicEnabled = true,
            Brand = new HostBrandSettings
            {
                Name = "Dragon MU",
                ShortDescription = "Classic 0.97d, Season 6.3, Season 9, and Arena realms under one server.",
                LogoFileName = "host-logo.png",
                LogoVersion = "1234",
                AccentColor = "#c98b32",
                BackgroundColor = "#12151f",
                PanelColor = "#1b2130",
                TextColor = "#eef2ff",
                WebsiteLink = "https://dragonmu.example/",
                DiscordLink = "https://discord.gg/dragonmu",
                ZaloLink = "https://zalo.me/g/dragonmu",
                FacebookLink = "https://facebook.com/dragonmu",
                MigratedFromSeasonSix = true,
            },
        };

        HostSettingsStore.Save(path, settings);
        var loaded = HostSettingsStore.TryLoad(path);

        Assert.That(loaded, Is.Not.Null);
        Assert.That(loaded!.ClassicEnabled, Is.True);
        Assert.That(loaded.Brand.Name, Is.EqualTo("Dragon MU"));
        Assert.That(loaded.Brand.EffectiveName, Is.EqualTo("Dragon MU"));
        Assert.That(loaded.Brand.LogoFileName, Is.EqualTo("host-logo.png"));
        Assert.That(loaded.Brand.EffectiveWebsiteLogoUrl, Is.EqualTo("/website/brand-logo?v=1234"));
        Assert.That(typeof(HostBrandSettings).GetProperty("LogoUrl"), Is.Null, "External LogoUrl field should be dropped (uploaded logo only).");
        Assert.That(loaded.Brand.AccentColor, Is.EqualTo("#c98b32"));
        Assert.That(loaded.Brand.BackgroundColor, Is.EqualTo("#12151f"));
        Assert.That(loaded.Brand.PanelColor, Is.EqualTo("#1b2130"));
        Assert.That(loaded.Brand.TextColor, Is.EqualTo("#eef2ff"));
        Assert.That(loaded.Brand.WebsiteLink, Is.EqualTo("https://dragonmu.example/"));
        Assert.That(loaded.Brand.DiscordLink, Is.EqualTo("https://discord.gg/dragonmu"));
        Assert.That(loaded.Brand.ZaloLink, Is.EqualTo("https://zalo.me/g/dragonmu"));
        Assert.That(loaded.Brand.FacebookLink, Is.EqualTo("https://facebook.com/dragonmu"));
        Assert.That(loaded.Brand.MigratedFromSeasonSix, Is.True);
    }

    /// <summary>Migrates existing S6.3 brand automatically once when shared brand is unset.</summary>
    [Test]
    public void ApplySeasonSixBrandMigration_MigratesOnceWhenUnset_AndPreservesExplicitBrand()
    {
        var settings = new HostSettings();
        var migrated = settings.ApplySeasonSixBrandMigration(
            "Phoenix S6",
            "Friendly community server",
            "#d9a441",
            "#101218",
            "#181d26",
            "#f3f4f6",
            "https://phoenix.example/",
            "https://discord.gg/phoenix",
            "https://zalo.me/phoenix",
            "https://facebook.com/phoenix");

        Assert.That(migrated, Is.True);
        Assert.That(settings.Brand.MigratedFromSeasonSix, Is.True);
        Assert.That(settings.Brand.Name, Is.EqualTo("Phoenix S6"));
        Assert.That(settings.Brand.AccentColor, Is.EqualTo("#d9a441"));
        Assert.That(settings.Brand.WebsiteLink, Is.EqualTo("https://phoenix.example/"));

        var secondPass = settings.ApplySeasonSixBrandMigration("Overwrite Attempt", accentColor: "#111111");
        Assert.That(secondPass, Is.False);
        Assert.That(settings.Brand.Name, Is.EqualTo("Phoenix S6"));
        Assert.That(settings.Brand.AccentColor, Is.EqualTo("#d9a441"));
    }

    /// <summary>Validates brand name rules, hex colors, and HTTPS links in EN and VI.</summary>
    [Test]
    public void HostBrandValidator_RejectsInvalidInputsWithEnAndViMessages()
    {
        var invalid = new HostBrandSettings
        {
            Name = "<script>alert(1)</script>",
            AccentColor = "gold",
            WebsiteLink = "http://insecure.example/",
        };

        var errorsEn = HostSettingsValidator.ValidateBrand(invalid, requireName: true, vi: false);
        var errorsVi = HostSettingsValidator.ValidateBrand(invalid, requireName: true, vi: true);

        Assert.That(errorsEn, Has.Count.GreaterThanOrEqualTo(3));
        Assert.That(errorsVi, Has.Count.GreaterThanOrEqualTo(3));
        Assert.That(string.Join(" ", errorsEn), Does.Contain("HTTPS").Or.Contain("https"));
        Assert.That(string.Join(" ", errorsVi), Does.Contain("HTTPS").Or.Contain("https"));

        var emptyNameErrors = HostSettingsValidator.ValidateBrand(new HostBrandSettings { Name = "   " }, requireName: true, vi: false);
        Assert.That(emptyNameErrors, Is.Not.Empty);

        var longNameErrors = HostSettingsValidator.ValidateBrand(new HostBrandSettings { Name = new string('A', 61) }, requireName: true, vi: true);
        Assert.That(longNameErrors, Is.Not.Empty);
    }

    /// <summary>Refuses oversized files, wrong types (SVG + non-image bytes), and animated images (GIF/APNG/WebP ANIM).</summary>
    [Test]
    public void HostBrandLogoProcessor_RejectsOversizedSvgAnimatedAndNonImageBytes()
    {
        var oversized = new byte[(2 * 1024 * 1024) + 32];
        var oversizedRes = HostBrandLogoProcessor.ProcessUpload(oversized, "logo.png", "image/png", vi: false);
        Assert.That(oversizedRes.Ok, Is.False);

        var svgBytes = Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\"><script>alert(1)</script></svg>");
        Assert.That(HostBrandLogoProcessor.ProcessUpload(svgBytes, "logo.svg", "image/svg+xml", vi: false).Ok, Is.False);
        Assert.That(HostBrandLogoProcessor.ProcessUpload(svgBytes, "disguised.png", "image/png", vi: true).Ok, Is.False);

        var randomText = Encoding.UTF8.GetBytes("not an image payload at all");
        Assert.That(HostBrandLogoProcessor.ProcessUpload(randomText, "evil.exe", "application/octet-stream", vi: false).Ok, Is.False);

        var gifBytes = Encoding.ASCII.GetBytes("GIF89a\x01\x00\x01\x00\x80\x00\x00\x00\x00\x00\xff\xff\xff!\xf9\x04\x00\x00\x00\x00\x00,\x00\x00\x00\x00\x01\x00\x01\x00\x00\x02\x02D\x01\x00;");
        Assert.That(HostBrandLogoProcessor.ProcessUpload(gifBytes, "anim.gif", "image/gif", vi: false).Ok, Is.False);

        var apng = BuildSyntheticPng(16, 16, includeApngActl: true);
        var apngRes = HostBrandLogoProcessor.ProcessUpload(apng, "apng.png", "image/png", vi: false);
        Assert.That(apngRes.Ok, Is.False);

        var animatedWebp = BuildSyntheticWebp(includeAnim: true);
        var animWebpRes = HostBrandLogoProcessor.ProcessUpload(animatedWebp, "anim.webp", "image/webp", vi: false);
        Assert.That(animWebpRes.Ok, Is.False);
    }

    /// <summary>Resizes oversized PNG to bounded dimensions and strips PNG/JPEG/WebP metadata chunks cleanly.</summary>
    [Test]
    public void HostBrandLogoProcessor_ResizesPngAndStripsMetadataFromPngJpegAndWebp()
    {
        var largePngWithMeta = BuildSyntheticPng(512, 256, includeTextMetadata: true, includeExifMetadata: true);
        var pngRes = HostBrandLogoProcessor.ProcessUpload(largePngWithMeta, "guild.png", "image/png", vi: false);

        Assert.That(pngRes.Ok, Is.True, pngRes.Error);
        Assert.That(pngRes.ContentType, Is.EqualTo("image/png"));
        Assert.That(pngRes.FileName, Is.EqualTo("host-logo.png"));
        Assert.That(pngRes.Width, Is.EqualTo(256));
        Assert.That(pngRes.Height, Is.EqualTo(128));
        Assert.That(Encoding.ASCII.GetString(pngRes.Data), Does.Not.Contain("tEXt"));
        Assert.That(Encoding.ASCII.GetString(pngRes.Data), Does.Not.Contain("eXIf"));
        Assert.That(Encoding.ASCII.GetString(pngRes.Data), Does.Not.Contain("SecretGPS"));

        var jpegWithMeta = BuildSyntheticJpegWithExifAndComment(64, 64);
        var jpegRes = HostBrandLogoProcessor.ProcessUpload(jpegWithMeta, "banner.jpg", "image/jpeg", vi: false);

        Assert.That(jpegRes.Ok, Is.True, jpegRes.Error);
        Assert.That(jpegRes.ContentType, Is.EqualTo("image/jpeg"));
        Assert.That(jpegRes.FileName, Is.EqualTo("host-logo.jpg"));
        Assert.That(Encoding.ASCII.GetString(jpegRes.Data), Does.Not.Contain("Exif"));
        Assert.That(Encoding.ASCII.GetString(jpegRes.Data), Does.Not.Contain("CameraSecret"));

        var webpWithMeta = BuildSyntheticWebp(includeAnim: false, includeExifAndXmp: true);
        var webpRes = HostBrandLogoProcessor.ProcessUpload(webpWithMeta, "mark.webp", "image/webp", vi: false);

        Assert.That(webpRes.Ok, Is.True, webpRes.Error);
        Assert.That(webpRes.ContentType, Is.EqualTo("image/webp"));
        Assert.That(webpRes.FileName, Is.EqualTo("host-logo.webp"));
        Assert.That(Encoding.ASCII.GetString(webpRes.Data), Does.Not.Contain("EXIF"));
        Assert.That(Encoding.ASCII.GetString(webpRes.Data), Does.Not.Contain("XMP "));
        Assert.That(Encoding.ASCII.GetString(webpRes.Data), Does.Not.Contain("SecretOwner"));
    }

    /// <summary>Backups and restores preserve shared host brand settings and uploaded save/brand/ logo files.</summary>
    [Test]
    public void ControlOperations_BackupAndRestore_PreservesSharedBrandAndLogo()
    {
        var saveDir = Path.Combine(this._tempDir, "save");
        var settingsPath = Path.Combine(saveDir, "hnmo-settings.json");
        var png = HostBrandLogoProcessor.ProcessUpload(BuildSyntheticPng(32, 32), "logo.png", "image/png", vi: false);
        Assert.That(png.Ok, Is.True);

        var brandDir = HostBrandLogoProcessor.ResolveBrandDirectory(settingsPath);
        var savedLogoName = HostBrandLogoProcessor.SaveProcessedLogo(settingsPath, png.FileName, png.Data);

        var settings = new HostSettings
        {
            Brand = new HostBrandSettings
            {
                Name = "Valkyrie MU",
                LogoFileName = savedLogoName,
                LogoVersion = "1",
                AccentColor = "#d99b38",
            },
        };
        HostSettingsStore.Save(settingsPath, settings);

        var backup = ControlOperations.CreateBackupZip(saveDir);
        Assert.That(File.Exists(Path.Combine(saveDir, "backups", backup.FileName)), Is.True);

        File.Delete(settingsPath);
        Directory.Delete(brandDir, recursive: true);

        ControlOperations.RestoreBackupZip(saveDir, backup.FileName);

        var restored = HostSettingsStore.TryLoad(settingsPath);
        var loadedLogo = HostBrandLogoProcessor.TryLoadLogo(settingsPath, restored?.Brand.LogoFileName);
        Assert.That(restored, Is.Not.Null);
        Assert.That(restored!.Brand.Name, Is.EqualTo("Valkyrie MU"));
        Assert.That(restored.Brand.AccentColor, Is.EqualTo("#d99b38"));
        Assert.That(HostBrandLogoProcessor.HasLogoFile(settingsPath, restored.Brand.LogoFileName), Is.True);
        Assert.That(HostBrandLogoProcessor.HasLogoFile(settingsPath, "../evil.png"), Is.False);
        Assert.That(loadedLogo, Is.Not.Null);
        Assert.That(loadedLogo!.Value.ContentType, Is.EqualTo("image/png"));
        Assert.That(loadedLogo.Value.Bytes, Is.EqualTo(png.Data));
    }

    /// <summary>Must-Fix #2: S6.3 migration sanitizes dirty legacy fields so subsequent HostSettings saves validate cleanly.</summary>
    [Test]
    public void ApplySeasonSixBrandMigration_SanitizesUnsafeLegacyValues_SoSubsequentSettingsValidate()
    {
        var settings = new HostSettings();
        var migrated = settings.ApplySeasonSixBrandMigration(
            "<script>Phoenix</script>\\ \u202E\u200B",
            "Fast <b>MU</b>\u200B\uFEFF realms",
            "gold",
            "#123",
            null,
            null,
            "http://plain-http.example/",
            "javascript:alert(1)");

        Assert.That(migrated, Is.True);
        Assert.That(settings.Brand.Name, Does.Not.Contain("<").And.Not.Contain(">").And.Not.Contain("\\"));
        Assert.That(settings.Brand.Name.Any(HostBrandSettings.IsDisallowedHiddenUnicode), Is.False);
        Assert.That(settings.Brand.Name, Does.Contain("Phoenix"));
        Assert.That(settings.Brand.ShortDescription, Does.Not.Contain("<").And.Not.Contain(">"));
        Assert.That(settings.Brand.ShortDescription.Any(HostBrandSettings.IsDisallowedHiddenUnicode), Is.False);
        Assert.That(settings.Brand.AccentColor, Is.EqualTo(string.Empty));
        Assert.That(settings.Brand.BackgroundColor, Is.EqualTo(string.Empty));
        Assert.That(settings.Brand.WebsiteLink, Is.EqualTo(string.Empty));
        Assert.That(settings.Brand.DiscordLink, Is.EqualTo(string.Empty));

        var postMigrationErrors = HostSettingsValidator.Validate(settings, checkPortAvailability: false);
        Assert.That(postMigrationErrors, Is.Empty);
    }

    /// <summary>Must-Fix #3: validator rejects and sanitizer/EffectiveName strips bidi and zero-width characters.</summary>
    [TestCase('\u200B')]
    [TestCase('\u200F')]
    [TestCase('\u202A')]
    [TestCase('\u202E')]
    [TestCase('\u2066')]
    [TestCase('\u2069')]
    [TestCase('\uFEFF')]
    public void HostBrandValidator_AndEffectiveName_RejectAndStripHiddenBidiAndZeroWidthChars(char hidden)
    {
        var hostile = new HostBrandSettings
        {
            Name = $"Valkyrie{hidden}MU",
            ShortDescription = $"Clean{hidden}Text",
        };

        var errorsEn = HostSettingsValidator.ValidateBrand(hostile, requireName: true, vi: false);
        Assert.That(errorsEn, Is.Not.Empty);
        Assert.That(hostile.EffectiveName, Is.EqualTo("ValkyrieMU"));
        Assert.That(hostile.EffectiveName.IndexOf(hidden), Is.EqualTo(-1));
    }

    /// <summary>Should-Fix #2: PNG inflate bomb whose decompressed size exceeds expected IHDR scanline length fails cleanly.</summary>
    [Test]
    public void HostBrandLogoProcessor_RejectsPngWithInflatedDecompressedStream()
    {
        using var ms = new MemoryStream();
        ms.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(0, 4), 1);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4, 4), 1);
        ihdr[8] = 8;
        ihdr[9] = 6;
        WritePngChunk(ms, "IHDR", ihdr);

        // Claims 1x1 RGBA (5 scanline bytes expected), but zlib stream inflates to 64 KB.
        var bomb = new byte[64 * 1024];
        using (var idatMs = new MemoryStream())
        {
            using (var zlib = new ZLibStream(idatMs, CompressionLevel.Optimal, leaveOpen: true))
            {
                zlib.Write(bomb, 0, bomb.Length);
            }

            WritePngChunk(ms, "IDAT", idatMs.ToArray());
        }

        WritePngChunk(ms, "IEND", []);
        var result = HostBrandLogoProcessor.ProcessUpload(ms.ToArray(), "bomb.png", "image/png", vi: false);
        Assert.That(result.Ok, Is.False);
    }

    private static byte[] BuildSyntheticPng(int width, int height, bool includeTextMetadata = false, bool includeExifMetadata = false, bool includeApngActl = false)
    {
        using var ms = new MemoryStream();
        ms.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);

        var ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(0, 4), width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4, 4), height);
        ihdr[8] = 8; // 8-bit
        ihdr[9] = 6; // RGBA
        WritePngChunk(ms, "IHDR", ihdr);

        if (includeApngActl)
        {
            var actl = new byte[8];
            BinaryPrimitives.WriteInt32BigEndian(actl.AsSpan(0, 4), 2);
            BinaryPrimitives.WriteInt32BigEndian(actl.AsSpan(4, 4), 0);
            WritePngChunk(ms, "acTL", actl);
        }

        if (includeTextMetadata)
        {
            WritePngChunk(ms, "tEXt", Encoding.ASCII.GetBytes("Comment\0SecretGPS-12.34"));
        }

        if (includeExifMetadata)
        {
            WritePngChunk(ms, "eXIf", Encoding.ASCII.GetBytes("MM\0*SecretGPS"));
        }

        var rowSize = 1 + (width * 4);
        var raw = new byte[height * rowSize];
        for (var y = 0; y < height; y++)
        {
            var rowStart = y * rowSize;
            raw[rowStart] = 0;
            for (var x = 0; x < width; x++)
            {
                var px = rowStart + 1 + (x * 4);
                raw[px] = 212;
                raw[px + 1] = 162;
                raw[px + 2] = 68;
                raw[px + 3] = 255;
            }
        }

        using (var idatMs = new MemoryStream())
        {
            using (var zlib = new ZLibStream(idatMs, CompressionLevel.Fastest, leaveOpen: true))
            {
                zlib.Write(raw, 0, raw.Length);
            }

            WritePngChunk(ms, "IDAT", idatMs.ToArray());
        }

        WritePngChunk(ms, "IEND", []);
        return ms.ToArray();
    }

    private static void WritePngChunk(Stream stream, string type, byte[] data)
    {
        Span<byte> len = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(len, data.Length);
        stream.Write(len);
        var typeBytes = Encoding.ASCII.GetBytes(type);
        stream.Write(typeBytes);
        stream.Write(data);
        Span<byte> crc = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crc, ComputeCrc32(typeBytes, data));
        stream.Write(crc);
    }

    private static uint ComputeCrc32(ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        var crc = 0xFFFFFFFFu;
        crc = UpdateCrc(crc, type);
        crc = UpdateCrc(crc, data);
        return crc ^ 0xFFFFFFFFu;

        static uint UpdateCrc(uint c, ReadOnlySpan<byte> bytes)
        {
            foreach (var b in bytes)
            {
                c ^= b;
                for (var k = 0; k < 8; k++)
                {
                    c = (c & 1) != 0 ? (c >> 1) ^ 0xEDB88320u : c >> 1;
                }
            }

            return c;
        }
    }

    private static byte[] BuildSyntheticJpegWithExifAndComment(int width, int height)
    {
        using var ms = new MemoryStream();
        ms.Write([0xFF, 0xD8]); // SOI
        ms.Write([0xFF, 0xE0, 0x00, 0x10]); // APP0 JFIF (length 16)
        ms.Write(Encoding.ASCII.GetBytes("JFIF\0\x01\x01\x00\x00\x01\x00\x01\x00\x00"));

        var exif = Encoding.ASCII.GetBytes("Exif\0\0CameraSecretData");
        ms.Write([0xFF, 0xE1]); // APP1 EXIF
        WriteUInt16Be(ms, (ushort)(exif.Length + 2));
        ms.Write(exif);

        var comment = Encoding.ASCII.GetBytes("CameraSecretComment");
        ms.Write([0xFF, 0xFE]); // COM
        WriteUInt16Be(ms, (ushort)(comment.Length + 2));
        ms.Write(comment);

        // SOF0: 8-bit, height, width, 1 component
        ms.Write([0xFF, 0xC0, 0x00, 0x0B, 0x08]);
        WriteUInt16Be(ms, (ushort)height);
        WriteUInt16Be(ms, (ushort)width);
        ms.Write([0x01, 0x01, 0x11, 0x00]);

        // SOS + entropy + EOI
        ms.Write([0xFF, 0xDA, 0x00, 0x08, 0x01, 0x01, 0x00, 0x00, 0x3F, 0x00]);
        ms.Write([0x00, 0xFF, 0xD9]);
        return ms.ToArray();
    }

    private static byte[] BuildSyntheticWebp(bool includeAnim, bool includeExifAndXmp = false)
    {
        using var body = new MemoryStream();
        body.Write(Encoding.ASCII.GetBytes("WEBP"));

        // VP8X (10 bytes): flags byte (bit 1 = anim 0x02, bit 2 = xmp 0x04, bit 3 = exif 0x08), 3-byte canvas w-1, 3-byte h-1
        byte flags = 0;
        if (includeAnim)
        {
            flags |= 0x02;
        }

        if (includeExifAndXmp)
        {
            flags |= 0x08 | 0x04;
        }

        byte[] vp8x = [flags, 0x00, 0x00, 0x00, 0x3F, 0x00, 0x00, 0x3F, 0x00, 0x00]; // 64x64
        WriteRiffChunk(body, "VP8X", vp8x);

        if (includeAnim)
        {
            WriteRiffChunk(body, "ANIM", [0, 0, 0, 0, 0, 0]);
        }

        // Minimal VP8 bitstream placeholder chunk
        WriteRiffChunk(body, "VP8 ", [0x00, 0x00, 0x00, 0x00]);

        if (includeExifAndXmp)
        {
            WriteRiffChunk(body, "EXIF", Encoding.ASCII.GetBytes("SecretOwnerExif"));
            WriteRiffChunk(body, "XMP ", Encoding.ASCII.GetBytes("<x:xmpmeta>SecretOwnerXmp</x:xmpmeta>"));
        }

        using var riff = new MemoryStream();
        riff.Write(Encoding.ASCII.GetBytes("RIFF"));
        Span<byte> size = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(size, (uint)body.Length);
        riff.Write(size);
        riff.Write(body.ToArray());
        return riff.ToArray();
    }

    private static void WriteRiffChunk(Stream stream, string fourCc, byte[] data)
    {
        stream.Write(Encoding.ASCII.GetBytes(fourCc));
        Span<byte> len = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(len, (uint)data.Length);
        stream.Write(len);
        stream.Write(data);
        if ((data.Length & 1) != 0)
        {
            stream.WriteByte(0);
        }
    }

    private static void WriteUInt16Be(Stream stream, ushort value)
    {
        Span<byte> bytes = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(bytes, value);
        stream.Write(bytes);
    }
}
