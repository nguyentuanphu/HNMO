// <copyright file="EntitlementAuthorityTests.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.Tests;

using HNMO.GameLogic;
using HNMO.Integrity;
using HNMO.Security.Core;
using HNMO.Web.AdminPanel.Services;

/// <summary>How the server follows the answers of the security library (<see cref="EntitlementAuthority"/>).</summary>
[TestFixture]
[NonParallelizable]
public class EntitlementAuthorityTests
{
    private static readonly DateTime Now = new(2026, 12, 23, 1, 0, 0, DateTimeKind.Utc);
    private static readonly PlayerLicense Plan = new(true, 50, "Host", null, "ok", Folders: 3);
    private string? _previousLicence;

    /// <summary>A server with a paid plan for 50 players and three folders.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousLicence = DeveloperHub.LicenceFile;
        LicensedPlayerLimit.Reset();
        LicensedPlayerLimit.ResetVerification();
        DeveloperHub.LicenceFile = "plan";
        LicensedPlayerLimit.ConfigureBuildIntegrity(() => IntegrityStatus.Ok, (_, _) => Plan);
        LicensedPlayerLimit.ApplyLicence("plan"u8.ToArray(), Now);
    }

    /// <summary>Restores the start state.</summary>
    [TearDown]
    public void TearDown()
    {
        EntitlementAuthority.Reset();
        LicensedPlayerLimit.Reset();
        LicensedPlayerLimit.ResetVerification();
        DeveloperHub.LicenceFile = this._previousLicence;
    }

    /// <summary>When both agree, the plan is in force.</summary>
    [Test]
    public void BothAgree()
    {
        Answer(EntitlementReason.Licensed, 50, 3);
        Assert.Multiple(() =>
        {
            Assert.That(LicensedPlayerLimit.ReevaluateAndEnforce(Now), Is.EqualTo(50));
            Assert.That(LicensedPlayerLimit.Maximum, Is.EqualTo(50));
            Assert.That(LicensedPlayerLimit.FoldersAllowed(Now), Is.EqualTo(3));
            Assert.That(LicensedPlayerLimit.HasVerifiedEntitlement, Is.True);
            Assert.That(LicensedPlayerLimit.Reason, Is.EqualTo(EntitlementReason.Licensed));
        });
    }

    /// <summary>The library's stricter answer counts at every place which asks, and the host learns the reason.</summary>
    /// <param name="reason">The library's reason.</param>
    [TestCase(EntitlementReason.PackageChanged)]
    [TestCase(EntitlementReason.LibraryMissing)]
    [TestCase(EntitlementReason.Withdrawn)]
    [TestCase(EntitlementReason.NotConfirmed)]
    public void StricterAnswerCountsEverywhere(EntitlementReason reason)
    {
        Answer(reason, 10, 1);
        Assert.Multiple(() =>
        {
            Assert.That(LicensedPlayerLimit.ReevaluateAndEnforce(Now), Is.EqualTo(10), "the regular check");
            Assert.That(LicensedPlayerLimit.Maximum, Is.EqualTo(10), "the connect server");
            Assert.That(LicensedPlayerLimit.FoldersAllowed(Now), Is.EqualTo(1), "the folder count");
            Assert.That(LicensedPlayerLimit.Reason, Is.EqualTo(reason));
            Assert.That(LicensedPlayerLimit.Licensee, Is.Null);
            Assert.That(LicensedPlayerLimit.IsWaitingForConfirmation, Is.EqualTo(reason == EntitlementReason.NotConfirmed));
        });

        for (var i = 0; i < 10; i++)
        {
            Assert.That(LicensedPlayerLimit.TryAdmit(null, $"player{i}"), Is.True);
        }

        Assert.That(LicensedPlayerLimit.TryAdmit(null, "player10"), Is.False, "the login");
    }

    /// <summary>The library never gives more than the program worked out.</summary>
    [Test]
    public void LooserAnswerChangesNothing()
    {
        Answer(EntitlementReason.Licensed, 500, 9);
        Assert.Multiple(() =>
        {
            Assert.That(LicensedPlayerLimit.ReevaluateAndEnforce(Now), Is.EqualTo(50));
            Assert.That(LicensedPlayerLimit.FoldersAllowed(Now), Is.EqualTo(3));
        });
    }

    /// <summary>The plan comes back by itself when the reason is over, and nobody in the game was thrown out meanwhile.</summary>
    [Test]
    public void PlanComesBackByItself()
    {
        Answer(EntitlementReason.Licensed, 50, 3);
        for (var i = 0; i < 20; i++)
        {
            Assert.That(LicensedPlayerLimit.TryAdmit(null, $"player{i}"), Is.True);
        }

        Answer(EntitlementReason.LibraryMissing, 10, 1);
        Assert.That(LicensedPlayerLimit.TryAdmit(null, "late"), Is.False);
        Assert.That(LicensedPlayerLimit.Count, Is.EqualTo(20), "the players in the game stay");
        Assert.That(LicensedPlayerLimit.TryAdmit(null, "player3"), Is.True, "a player who holds a place comes back in");

        Answer(EntitlementReason.Licensed, 50, 3);
        Assert.That(LicensedPlayerLimit.TryAdmit(null, "late"), Is.True);
        Assert.That(LicensedPlayerLimit.Reason, Is.EqualTo(EntitlementReason.Licensed));
    }

    /// <summary>A release which brought the library misses it: the free server, with the reason; a developer's build doesn't care.</summary>
    /// <param name="isRequired">Whether the release brought the library.</param>
    [TestCase(true)]
    [TestCase(false)]
    public void MissingLibrary(bool isRequired)
    {
        Assume.That(IntegrityVerifier.GetSecurityBridge().HasEntitlementRules, Is.False);
        EntitlementAuthority.IsRequiredForTests = isRequired;
        var answer = EntitlementAuthority.Evaluate(new EntitlementQuery());
        Assert.Multiple(() =>
        {
            Assert.That(EntitlementAuthority.IsLibraryMissing, Is.EqualTo(isRequired));
            Assert.That(answer, Is.EqualTo(EntitlementAnswer.Free(isRequired ? EntitlementReason.LibraryMissing : EntitlementReason.NoLicence)));
            Assert.That(EntitlementAuthority.Admits(new EntitlementQuery(), 9), Is.True);
            Assert.That(EntitlementAuthority.Admits(new EntitlementQuery(), 10), Is.False);
        });
    }

    /// <summary>The library is one of the listed files: when it is gone, the host reads about the library, not about changed files.</summary>
    /// <param name="isRequired">Whether the release brought the library.</param>
    [TestCase(true)]
    [TestCase(false)]
    public void MissingLibraryIsAChangedFileToo(bool isRequired)
    {
        Assume.That(IntegrityVerifier.GetSecurityBridge().HasEntitlementRules, Is.False);
        EntitlementAuthority.IsRequiredForTests = isRequired;
        LicensedPlayerLimit.ConfigureBuildIntegrity(() => IntegrityStatus.FileMismatch);
        Assert.That(LicensedPlayerLimit.ReevaluateAndEnforce(Now), Is.EqualTo(10));
        Assert.That(LicensedPlayerLimit.Reason, Is.EqualTo(isRequired ? EntitlementReason.LibraryMissing : EntitlementReason.PackageChanged));
    }

    /// <summary>A free server without a licence keeps its ten players, whatever the library says.</summary>
    [Test]
    public void FreeServer()
    {
        LicensedPlayerLimit.ResetVerification();
        DeveloperHub.LicenceFile = null;
        LicensedPlayerLimit.ConfigureBuildIntegrity(() => IntegrityStatus.Ok);
        Assert.Multiple(() =>
        {
            Assert.That(LicensedPlayerLimit.ReevaluateAndEnforce(Now), Is.EqualTo(10));
            Assert.That(LicensedPlayerLimit.Reason, Is.EqualTo(EntitlementReason.NoLicence));
            Assert.That(LicensedPlayerLimit.HasVerifiedEntitlement, Is.False);
        });
    }

    /// <summary>The host is told in both languages what is wrong with the program files; the plan is only mentioned when there is one.</summary>
    /// <param name="reason">The reason.</param>
    /// <param name="english">A word of the English text.</param>
    /// <param name="vietnamese">A word of the Vietnamese text.</param>
    [TestCase(EntitlementReason.LibraryMissing, "security library", "Thư viện bảo mật")]
    [TestCase(EntitlementReason.PackageChanged, "program files were changed", "tệp chương trình")]
    public void HostIsTold(EntitlementReason reason, string english, string vietnamese)
    {
        Answer(EntitlementReason.Licensed, 50, 3);
        LicensedPlayerLimit.ReevaluateAndEnforce(Now);
        Assert.That(ServerPlanText.ProgramFilesAlert(), Is.Null);

        Answer(reason, 10, 1);
        LicensedPlayerLimit.ReevaluateAndEnforce(Now);
        var alert = ServerPlanText.HeartbeatAlert(null);
        Assert.That(alert?.En, Does.Contain(english).And.Contain("up to 10 players").And.Contain("comes back by itself"));
        Assert.That(alert?.Vi, Does.Contain(vietnamese).And.Contain("tối đa 10 người chơi").And.Contain("gói tự trở lại"));

        DeveloperHub.LicenceFile = null;
        Assert.That(ServerPlanText.ProgramFilesAlert()?.En, Does.Contain(english).And.Not.Contain("plan"));
    }

    private static void Answer(EntitlementReason reason, int players, int folders)
        => EntitlementAuthority.AnswerForTests = _ => new EntitlementAnswer(reason, players, folders, true);
}
