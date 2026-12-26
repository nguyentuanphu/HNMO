// <copyright file="EscrowLoginPrivacyTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.GameLogic.PlugIns.Escrow;

/// <summary>An escrow contract never shows a viewer the other parties' login names (audit 2.8).</summary>
[TestFixture]
public class EscrowLoginPrivacyTest
{
    /// <summary>The seller sees its own login only; the buyer its own; anyone else neither.</summary>
    [Test]
    public void EachViewerSeesOnlyItsOwnLogin()
    {
        var contract = new EscrowContract { SellerLogin = "seller1", SellerCharacter = "SellerDk", AcceptedByLogin = "buyer1", AcceptedByCharacter = "BuyerElf" };

        var seller = contract.WithoutOtherLogins("SELLER1");
        var buyer = contract.WithoutOtherLogins("buyer1");
        var other = contract.WithoutOtherLogins("someone");

        Assert.Multiple(() =>
        {
            Assert.That((seller.SellerLogin, seller.AcceptedByLogin), Is.EqualTo(("seller1", string.Empty)));
            Assert.That((buyer.SellerLogin, buyer.AcceptedByLogin), Is.EqualTo((string.Empty, "buyer1")));
            Assert.That((other.SellerLogin, other.AcceptedByLogin), Is.EqualTo((string.Empty, string.Empty)));
            Assert.That(other.SellerCharacter, Is.EqualTo("SellerDk"), "characters stay visible");
            Assert.That(contract.SellerLogin, Is.EqualTo("seller1"), "the stored contract is unchanged");
        });
    }

    /// <summary>Who opened a dispute: the own login name, SYSTEM, or for an admin every one; never the other party's.</summary>
    /// <param name="openedBy">The stored opener.</param>
    /// <param name="viewer">The viewer.</param>
    /// <param name="isAdmin">Whether an admin looks.</param>
    /// <param name="expected">What the viewer gets.</param>
    [TestCase("buyer1", "seller1", false, "")]
    [TestCase("seller1", "buyer1", false, "")]
    [TestCase("buyer1", "BUYER1", false, "buyer1")]
    [TestCase("buyer1", "", false, "")]
    [TestCase("SYSTEM", "seller1", false, "SYSTEM")]
    [TestCase("buyer1", "", true, "buyer1")]
    public void TheOpenerOfADisputeIsNotShownToTheOtherParty(string openedBy, string viewer, bool isAdmin, string expected)
    {
        var contract = new EscrowContract
        {
            Status = EscrowContractStatus.Disputed,
            SellerLogin = "seller1",
            AcceptedByLogin = "buyer1",
            DirectVnd = new EscrowDirectVndDetails { DisputeOpenedBy = openedBy, DisputeReason = "not paid" },
        };

        var seen = EscrowDirectVndEngine.ProjectForViewer(contract, viewer, isAdmin);

        Assert.That(seen.DirectVnd!.DisputeOpenedBy, Is.EqualTo(expected));
        Assert.That(seen.DirectVnd.DisputeReason, Is.EqualTo("not paid"));
        Assert.That(contract.DirectVnd.DisputeOpenedBy, Is.EqualTo(openedBy), "the stored contract is unchanged");
    }
}
