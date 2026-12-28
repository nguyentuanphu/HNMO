// <copyright file="ServerCoverage211To225Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.IO;
using System.Reflection;
using System.Text;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.MuHelper;
using HNMO.Interfaces;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.InMemory;
using HNMO.Security.Core;
using Moq;

/// <summary>Behavioral tests for server coverage audit rows 211-225 (<c>HNMO.Tests</c>).</summary>
[TestFixture]
public class ServerCoverage211To225Tests
{
    private static readonly MethodInfo DrawExcellentOptionsMethod = typeof(PrizeBag)
        .GetMethod("DrawExcellentOptions", BindingFlags.Static | BindingFlags.NonPublic)!;

    private static readonly MethodInfo WriteExtraItemSlotMethod = typeof(MuHelperBlobCodec)
        .GetMethod("WriteExtraItemSlot", BindingFlags.Static | BindingFlags.NonPublic)!;

    private static readonly MethodInfo TryExtractFolderNoRightsMethod = typeof(WorldDataMove)
        .GetMethod("TryExtractFolderNoRights", BindingFlags.Static | BindingFlags.NonPublic)!;

    /// <summary>Row 215: <see cref="PrizeBag"/> <c>DrawExcellentOptions</c> draws one guaranteed option and respects <c>AddChance</c> for additional options.</summary>
    [Test]
    public void Row215_PrizeBag_DrawExcellentOptions_DrawsGuaranteedAndStopsWhenAddChanceFails()
    {
        var provider = new InMemoryPersistenceContextProvider();
        using var context = provider.CreateNewContext();

        var def = context.CreateNew<ItemDefinition>();
        var optSet = context.CreateNew<ItemOptionDefinition>();
        optSet.MaximumOptionsPerItem = 2;
        optSet.AddChance = 0.5f;
        var exc1 = context.CreateNew<IncreasableItemOption>();
        exc1.OptionType = ItemOptionTypes.Excellent;
        exc1.Number = 1;
        var exc2 = context.CreateNew<IncreasableItemOption>();
        exc2.OptionType = ItemOptionTypes.Excellent;
        exc2.Number = 3;
        optSet.PossibleOptions.Add(exc1);
        optSet.PossibleOptions.Add(exc2);
        def.PossibleItemOptions.Add(optSet);

        var rand = new Mock<IRandomizer>();
        rand.Setup(r => r.NextInt(0, It.IsAny<int>())).Returns(0);
        rand.Setup(r => r.NextRandomBool(0.5)).Returns(false);

        var bits = (byte)DrawExcellentOptionsMethod.Invoke(null, [def, rand.Object])!;
        Assert.That(bits, Is.EqualTo(1));

        rand.Setup(r => r.NextRandomBool(0.5)).Returns(true);
        var bothBits = (byte)DrawExcellentOptionsMethod.Invoke(null, [def, rand.Object])!;
        Assert.That(bothBits, Is.EqualTo(0b101));
    }

    /// <summary>Row 216: <see cref="MuHelperBlobCodec"/> <c>WriteExtraItemSlot</c> writes UTF-8 runes without splitting multi-byte characters past slot capacity.</summary>
    [Test]
    public void Row216_MuHelperBlobCodec_WriteExtraItemSlot_RespectsRuneUtf8Boundary()
    {
        var blob = new byte[256];
        // 5 Vietnamese 'ă' runes = 10 bytes, plus 3 'ă' = 16 bytes (> 14 maxBytes) -> stops at 7 runes (14 bytes).
        WriteExtraItemSlotMethod.Invoke(null, [blob, 0, "ăăăăăăăă"]);

        var slice = blob.AsSpan(65, 15);
        Assert.That(slice[14], Is.EqualTo(0));
        var decoded = Encoding.UTF8.GetString(slice[..14]);
        Assert.That(decoded, Is.EqualTo("ăăăăăăă"));
    }

    /// <summary>Row 219: <see cref="LicenceBeatKeyStore.SignProof"/> returns null for blank machine IDs and signs proofs with a persisted Ed25519 key.</summary>
    [Test]
    public void Row219_LicenceBeatKeyStore_SignProof_CreatesKeyAndSignsMessage()
    {
        var prev = LicenceBeatKeyStore.StoreDirectoryOverrideForTests;
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-beatkey-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            LicenceBeatKeyStore.StoreDirectoryOverrideForTests = tempDir;

            Assert.That(LicenceBeatKeyStore.SignProof("   ", "msg"u8), Is.Null);

            var signed = LicenceBeatKeyStore.SignProof("MACH-219", "hello-proof"u8);
            Assert.That(signed, Is.Not.Null);
            Assert.That(Convert.FromBase64String(signed!.Value.PubKeySpkiBase64).Length, Is.GreaterThan(0));
            Assert.That(Convert.FromBase64String(signed.Value.SignatureBase64).Length, Is.EqualTo(64));
        }
        finally
        {
            LicenceBeatKeyStore.StoreDirectoryOverrideForTests = prev;
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    /// <summary>Row 223: <see cref="WorldDataMove"/> <c>TryExtractFolderNoRights</c> detects inner <see cref="UnauthorizedAccessException"/> and extracts relative save folder.</summary>
    [Test]
    public void Row223_WorldDataMove_TryExtractFolderNoRights_ExtractsInnerUnauthorizedFolder()
    {
        var saveDir = Path.Combine(Path.GetTempPath(), "hnmo_save_root");
        var blockedPath = Path.Combine(saveDir, "s9", "data.bin");
        var wrapped = new InvalidOperationException("outer", new UnauthorizedAccessException($"Access to the path '{blockedPath}' is denied."));

        var args = new object?[] { wrapped, saveDir, null };
        var found = (bool)TryExtractFolderNoRightsMethod.Invoke(null, args)!;
        Assert.That(found, Is.True);
        Assert.That((string?)args[2], Is.EqualTo("hnmo_save_root/s9"));

        var otherArgs = new object?[] { new InvalidOperationException("other"), saveDir, null };
        Assert.That((bool)TryExtractFolderNoRightsMethod.Invoke(null, otherArgs)!, Is.False);
        Assert.That(otherArgs[2], Is.Null);
    }

    /// <summary>Row 225: <see cref="NativeSecurityBridge.CheckPackage"/> validates arguments and falls back to managed verification when native rules are absent.</summary>
    [Test]
    public void Row225_NativeSecurityBridge_CheckPackage_ValidatesArgsAndFallsBackToManagedCheck()
    {
        using var bridge = NativeSecurityBridge.Create(nativeLibraryPath: null, requireNative: false);
        Assert.Throws<ArgumentException>(() => bridge.CheckPackage(string.Empty, "root"));
        Assert.Throws<ArgumentException>(() => bridge.CheckPackage("list", string.Empty));

        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-pkg225-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var status = bridge.CheckPackage(tempDir, tempDir);
            Assert.That(status, Is.EqualTo(SecurityIntegrityStatus.Unsigned));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }
}
