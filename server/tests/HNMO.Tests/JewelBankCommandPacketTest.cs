// <copyright file="JewelBankCommandPacketTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.GameLogic.PlugIns.JewelBank;
using HNMO.GameServer.MessageHandler;
using HNMO.Network.Packets.ClientToServer;

/// <summary>
/// The Jewel Bank's request as the web game sends it when the window opens: no key, ten bytes.
/// The server used to drop it (it wanted eleven), so the window stayed on "Loading" for good.
/// </summary>
[TestFixture]
public class JewelBankCommandPacketTest
{
    /// <summary>A command without a key is complete and is read with an empty key.</summary>
    [Test]
    public void AStateRequestWithoutAKeyIsAccepted()
    {
        // C1, length 10, F5 3A, action 1 (request), slot 0, amount 0: the bytes the web game sent.
        byte[] bytes = [0xC1, 0x0A, 0xF5, 0x3A, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00];
        HnmoJewelBankCommand command = bytes.AsMemory();

        Assert.That(bytes.Length, Is.GreaterThanOrEqualTo(HnmoJewelBankCommandHandlerPlugIn.MinimumLength));
        Assert.That(command.Action, Is.EqualTo(1));
        Assert.That(command.Key, Is.Empty);
    }

    /// <summary>The state sent while the plug-in is off says so, so the window can tell the player.</summary>
    [Test]
    public void TheTurnedOffStateSaysDisabled()
    {
        using var json = System.Text.Json.JsonDocument.Parse(HNMO.GameLogic.PlugIns.JewelBank.JewelBankStateWriter.DisabledState);
        Assert.That(json.RootElement.GetProperty("enabled").GetBoolean(), Is.False);
        Assert.That(json.RootElement.GetProperty("jewels").GetArrayLength(), Is.Zero);
    }

    /// <summary>The desktop window's tests read this answer: free, bound and empty balances, jewels in the bag, a price.</summary>
    [Test]
    public void TheDesktopGameReadsThisAnswer()
    {
        var configuration = new JewelBankConfiguration
        {
            Jewels =
            [
                new() { Key = "bless", NameEn = "Jewel of Bless", NameVi = "Ngọc Ước Nguyện", Group = 14, Number = 13, Enabled = true, MaxCapacity = 1000 },
                new() { Key = "soul", NameEn = "Jewel of Soul", NameVi = "Ngọc Tâm Linh", Group = 14, Number = 14, Enabled = true, MaxCapacity = 1000 },
                new() { Key = "chaos", NameEn = "Jewel of Chaos", NameVi = "Ngọc Hỗn Nguyên", Group = 12, Number = 15, Enabled = true, MaxCapacity = 1000 },
                new() { Key = "life", NameEn = "Jewel of Life", NameVi = "Ngọc Sinh Mệnh", Group = 14, Number = 16, Enabled = false, MaxCapacity = 1000 },
            ],
            DepositZenFee = 0,
            WithdrawZenFee = 1500,
            AllowClearMasterSkills = true,
            ClearMasterZen = 10_000_000,
            ClearMasterCoins = 50,
        };
        var engine = new JewelBankEngine(configuration, JewelBankStore.Open(null), enabled: true);
        var balances = new Dictionary<string, int> { ["bless"] = 234, ["bound:bless"] = 7, ["life"] = 3 };
        DesktopAnswerFiles.Check("jewel-bank", JewelBankStateWriter.WriteAccountState(
            engine,
            balances,
            pending: null,
            masterFree: 2,
            masterSpent: 11,
            bagJewels: [(20, "bless", "Jewel of Bless", "Ngọc Ước Nguyện", true), (31, "bless", "Jewel of Bless", "Ngọc Ước Nguyện", false), (40, "soul", "Jewel of Soul", "Ngọc Tâm Linh", true)],
            actionResult: "Ok",
            messageEn: "Deposited.",
            messageVi: "Đã gửi."));
        DesktopAnswerFiles.Check("jewel-bank-off", JewelBankStateWriter.DisabledState);
    }

    /// <summary>The numbers the desktop window sends are the ones this command reads.</summary>
    [Test]
    public void AWithdrawalNamesTheJewelAndTheAmount()
    {
        byte[] bytes = [0xC1, 0x10, 0xF5, 0x3A, 0x04, 0x00, 0x05, 0x00, 0x00, 0x00, (byte)'b', (byte)'l', (byte)'e', (byte)'s', (byte)'s', 0x00];
        HnmoJewelBankCommand command = bytes.AsMemory();
        Assert.That((command.Action, command.Amount, command.Key), Is.EqualTo(((byte)4, 5u, "bless")));
    }
}
