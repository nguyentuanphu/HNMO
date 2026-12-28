// <copyright file="ServerCoverage241To255Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.AntiCheat;
using HNMO.GameServer;
using HNMO.Persistence.InMemory;
using HNMO.Persistence.Initialization.Updates.SeasonNine;

/// <summary>Behavioral tests for server coverage audit rows 241-255 (<c>HNMO.Tests</c>).</summary>
[TestFixture]
public class ServerCoverage241To255Tests
{
    private static readonly MethodInfo RecordPlayFlagMethod = typeof(AntiCheatPlugIn)
        .GetMethod("RecordPlayFlagAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;

    /// <summary>Row 243: <see cref="SeasonNineTerrainUpdatePlugIn"/> static constructor populates terrain, gate, and spawn fixup tables.</summary>
    [Test]
    public void Row243_SeasonNineTerrainUpdatePlugIn_StaticTables_ArePopulated()
    {
        var terrainsField = typeof(SeasonNineTerrainUpdatePlugIn).GetField("Terrains", BindingFlags.Static | BindingFlags.NonPublic)!;
        var gatesField = typeof(SeasonNineTerrainUpdatePlugIn).GetField("Gates", BindingFlags.Static | BindingFlags.NonPublic)!;
        var spawnsField = typeof(SeasonNineTerrainUpdatePlugIn).GetField("Spawns", BindingFlags.Static | BindingFlags.NonPublic)!;

        var terrains = (Array)terrainsField.GetValue(null)!;
        var gates = (Array)gatesField.GetValue(null)!;
        var spawns = (Array)spawnsField.GetValue(null)!;

        Assert.That(terrains.Length, Is.EqualTo(30));
        Assert.That(gates.Length, Is.EqualTo(8));
        Assert.That(spawns.Length, Is.EqualTo(9));
    }

    /// <summary>Row 250: <see cref="SpectatorPacketAllowlist"/> static tables allow standard observer opcodes/subcodes and block private opcodes.</summary>
    [Test]
    public void Row250_SpectatorPacketAllowlist_AllowsObserverPacketsAndBlocksPrivateOnes()
    {
        Assert.That(SpectatorPacketAllowlist.AllowedCodes, Does.Contain((byte)0x15));
        Assert.That(SpectatorPacketAllowlist.IsAllowed(SpectatorPacketDirection.ServerToClient, 0x15), Is.True);
        Assert.That(SpectatorPacketAllowlist.IsAllowed(SpectatorPacketDirection.ClientToServer, 0x15), Is.False);
        Assert.That(SpectatorPacketAllowlist.IsAllowed(SpectatorPacketDirection.ServerToClient, 0x00), Is.False);
        Assert.That(SpectatorPacketAllowlist.IsAllowed(SpectatorPacketDirection.ServerToClient, 0xF3), Is.False);

        Assert.That(SpectatorPacketAllowlist.IsAllowed(SpectatorPacketDirection.ServerToClient, 0x26, 0xFE), Is.True);
        Assert.That(SpectatorPacketAllowlist.IsAllowed(SpectatorPacketDirection.ServerToClient, 0x26, 0xFD), Is.False);
        Assert.That(SpectatorPacketAllowlist.IsAllowed(SpectatorPacketDirection.ServerToClient, 0xBF, 0x0A), Is.True);
        Assert.That(SpectatorPacketAllowlist.IsAllowed(SpectatorPacketDirection.ServerToClient, 0xBF, 0x01), Is.False);
    }

    /// <summary>Row 254: <see cref="AntiCheatPlugIn"/> <c>RecordPlayFlagAsync</c> appends a violation entry and records a play flag without disconnecting the player.</summary>
    [Test]
    public async Task Row254_AntiCheatPlugIn_RecordPlayFlagAsync_WritesViolationAndPlayFlag()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"hnmo-ac254-{Guid.NewGuid():N}.json");
        try
        {
            var (player, _) = CastleSiegeRemoteViewTestHelper.CreatePlayer();
            var provider = new InMemoryPersistenceContextProvider();
            using var context = provider.CreateNewContext();
            var account = context.CreateNew<Account>();
            account.LoginName = "flag_acc";
            player.Account = account;

            var plugin = new AntiCheatPlugIn();
            var cfg = new AntiCheatConfiguration { FileName = tempFile, MaxAuditEntries = 50 };
            var flagResult = new AntiCheatFlagResult(true, "Steady rhythm", "Nhịp đều");
            var usage = new PcUsage(2, 3, 1, false);

            var vt = (ValueTask)RecordPlayFlagMethod.Invoke(plugin, [player, cfg, AntiCheatSignal.RoboticCadence, flagResult, usage])!;
            await vt.ConfigureAwait(false);

            var store = AntiCheatAuditStore.Open(tempFile);
            var violations = store.ListRecent();
            Assert.That(violations.Any(v => v.Account == "flag_acc" && v.ViolationType == "BotLikePlay"), Is.True);

            var flags = store.ListPlayFlags();
            Assert.That(flags.Any(f => f.Account == "flag_acc" && f.PcWindows == 2 && f.PcMaxWindows == 3), Is.True);
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }
}
