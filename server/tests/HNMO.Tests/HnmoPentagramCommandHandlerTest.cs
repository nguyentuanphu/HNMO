// <copyright file="HnmoPentagramCommandHandlerTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using Moq;
using HNMO.GameLogic;
using HNMO.Interfaces;
using HNMO.GameLogic.Views;
using HNMO.GameServer.MessageHandler;

/// <summary>
/// Tests for the packet shape rules of <see cref="HnmoPentagramCommandHandlerPlugIn"/> (<c>F5 5B</c>).
/// </summary>
[TestFixture]
public class HnmoPentagramCommandHandlerTest
{
    private Func<bool> _isSeasonNine = null!;

    /// <summary>The window belongs to Season 9 only.</summary>
    [SetUp]
    public void SetUp()
    {
        this._isSeasonNine = HnmoPentagramCommandHandlerPlugIn.IsSeasonNineRealm;
        HnmoPentagramCommandHandlerPlugIn.IsSeasonNineRealm = () => true;
    }

    /// <summary>Puts the check of the season back.</summary>
    [TearDown]
    public void TearDown() => HnmoPentagramCommandHandlerPlugIn.IsSeasonNineRealm = this._isSeasonNine;

    /// <summary>Only exactly 7 or 11 bytes with a matching C1 header are accepted.</summary>
    /// <param name="length">The real length.</param>
    /// <param name="headerLength">The length in the header.</param>
    /// <param name="expected">Whether the packet is accepted.</param>
    [TestCase(0, 0, false)]
    [TestCase(1, 1, false)]
    [TestCase(4, 4, false)]
    [TestCase(6, 6, false)]
    [TestCase(7, 7, true)]
    [TestCase(8, 8, false)]
    [TestCase(9, 9, false)]
    [TestCase(10, 10, false)]
    [TestCase(11, 11, true)]
    [TestCase(12, 12, false)]
    [TestCase(20, 20, false)]
    [TestCase(7, 11, false)]
    [TestCase(11, 7, false)]
    [TestCase(11, 12, false)]
    [TestCase(7, 0, false)]
    public void ChecksTheShape(int length, int headerLength, bool expected)
    {
        var packet = Build(length, headerLength, 2);
        Assert.That(HnmoPentagramCommandHandlerPlugIn.IsWellFormed(packet), Is.EqualTo(expected));
    }

    /// <summary>A packet with another header type is refused.</summary>
    [Test]
    public void RefusesAC2Header()
    {
        var packet = Build(7, 7, 2);
        packet[0] = 0xC2;
        Assert.That(HnmoPentagramCommandHandlerPlugIn.IsWellFormed(packet), Is.False);
    }

    /// <summary>Malformed packets and invalid actions answer nothing and change nothing.</summary>
    /// <param name="length">The real length.</param>
    /// <param name="headerLength">The length in the header.</param>
    /// <param name="action">The action.</param>
    [TestCase(0, 0, 2)]
    [TestCase(6, 6, 5)]
    [TestCase(8, 8, 5)]
    [TestCase(10, 10, 6)]
    [TestCase(12, 12, 7)]
    [TestCase(11, 7, 5)]
    [TestCase(7, 11, 6)]
    [TestCase(7, 7, 0)]
    [TestCase(7, 7, 9)]
    [TestCase(11, 11, 0)]
    [TestCase(11, 11, 9)]
    [TestCase(11, 11, 200)]
    public async Task IgnoresWhatIsNotValid(int length, int headerLength, int action)
    {
        var (player, pentagram, message) = await CreatePlayerAsync().ConfigureAwait(false);
        var money = player.Money;

        await new HnmoPentagramCommandHandlerPlugIn().HandlePacketAsync(player, Build(length, headerLength, (byte)action)).ConfigureAwait(false);

        pentagram.Verify(p => p.ShowPentagramAsync(It.IsAny<string>()), Times.Never);
        message.Verify(p => p.ShowMessageAsync(It.IsAny<string>(), It.IsAny<MessageType>()), Times.Never);
        Assert.That(player.Money, Is.EqualTo(money));
    }

    /// <summary>A 7 byte mix or extraction gets the TermsChanged state and the reload notice; nothing changes.</summary>
    /// <param name="action">The action.</param>
    /// <param name="language">The account language.</param>
    /// <param name="text">The expected notice.</param>
    [TestCase(5, "en", "Reload the game page to update before using Errtel. No Zen or items were lost.")]
    [TestCase(6, "vi", "Hãy tải lại trang game để cập nhật trước khi thao tác Errtel. Chưa mất Zen hay vật phẩm.")]
    [TestCase(7, "en", "Reload the game page to update before using Errtel. No Zen or items were lost.")]
    [TestCase(8, "en", "Reload the game page to update before using Errtel. No Zen or items were lost.")]
    public async Task SevenByteMixesGetTheNotice(int action, string language, string text)
    {
        var (player, pentagram, message) = await CreatePlayerAsync(language).ConfigureAwait(false);
        var money = player.Money;
        string? json = null;
        pentagram.Setup(p => p.ShowPentagramAsync(It.IsAny<string>())).Callback((string j) => json = j).Returns(ValueTask.CompletedTask);

        await new HnmoPentagramCommandHandlerPlugIn().HandlePacketAsync(player, Build(7, 7, (byte)action)).ConfigureAwait(false);

        message.Verify(p => p.ShowMessageAsync(text, MessageType.BlueNormal), Times.Once);
        Assert.That(json, Is.Not.Null);

        // The test realm has no Season 9 plug-in, so the state is the "off" one; in a Season 9 realm it carries result TermsChanged.
        Assert.That(json, Is.EqualTo(HNMO.GameLogic.PlugIns.SeasonNineSystems.PentagramStateWriter.DisabledState));
        Assert.That(player.Money, Is.EqualTo(money));
    }

    /// <summary>The older actions (1 to 4) with 7 bytes answer the state and give no notice.</summary>
    /// <param name="action">The action.</param>
    [TestCase(1)]
    [TestCase(2)]
    [TestCase(3)]
    [TestCase(4)]
    public async Task SevenByteBasicActionsGetNoNotice(int action)
    {
        var (player, pentagram, message) = await CreatePlayerAsync().ConfigureAwait(false);

        await new HnmoPentagramCommandHandlerPlugIn().HandlePacketAsync(player, Build(7, 7, (byte)action)).ConfigureAwait(false);

        pentagram.Verify(p => p.ShowPentagramAsync(It.IsAny<string>()), Times.Once);
        message.Verify(p => p.ShowMessageAsync(It.IsAny<string>(), It.IsAny<MessageType>()), Times.Never);
    }

    /// <summary>An 11 byte mix reaches the action (a stale or valid token is judged there), with no reload notice.</summary>
    /// <param name="action">The action.</param>
    [TestCase(5)]
    [TestCase(6)]
    [TestCase(7)]
    [TestCase(8)]
    public async Task ElevenByteMixesRunWithoutNotice(int action)
    {
        var (player, pentagram, message) = await CreatePlayerAsync().ConfigureAwait(false);
        string? json = null;
        pentagram.Setup(p => p.ShowPentagramAsync(It.IsAny<string>())).Callback((string j) => json = j).Returns(ValueTask.CompletedTask);

        await new HnmoPentagramCommandHandlerPlugIn().HandlePacketAsync(player, Build(11, 11, (byte)action, 0xDEADBEEF)).ConfigureAwait(false);

        pentagram.Verify(p => p.ShowPentagramAsync(It.IsAny<string>()), Times.Once);
        message.Verify(p => p.ShowMessageAsync(It.IsAny<string>(), It.IsAny<MessageType>()), Times.Never);
        Assert.That(json, Does.Not.Contain("TermsChanged"));
    }

    private static byte[] Build(int length, int headerLength, byte action, uint terms = 0)
    {
        var packet = new byte[length];
        if (length > 0)
        {
            packet[0] = 0xC1;
        }

        if (length > 1)
        {
            packet[1] = (byte)headerLength;
        }

        if (length > 3)
        {
            packet[2] = 0xF5;
            packet[3] = 0x5B;
        }

        if (length > 4)
        {
            packet[4] = action;
        }

        if (length >= 11)
        {
            BitConverter.TryWriteBytes(packet.AsSpan(7, 4), terms);
        }

        return packet;
    }

    private static async ValueTask<(Player Player, Mock<IHnmoPentagramViewPlugIn> Pentagram, Mock<IShowMessagePlugIn> Message)> CreatePlayerAsync(string language = "en")
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.Account = new HNMO.Persistence.BasicModel.Account { LoginName = "p" + Guid.NewGuid().ToString("N")[..6], LanguageIsoCode = language };
        player.SelectedCharacter!.Name = "C" + Guid.NewGuid().ToString("N")[..4];
        await player.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        return (player, Mock.Get(player.ViewPlugIns.GetPlugIn<IHnmoPentagramViewPlugIn>()!), Mock.Get(player.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!));
    }
}
