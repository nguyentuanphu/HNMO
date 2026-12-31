// <copyright file="LicenceConcurrencyL6Tests.Withdrawals.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.Tests;

using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using HNMO.GameLogic;
using HNMO.Integrity;
using HNMO.Security.Core;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.Security;

/// <summary>The hub's signed list of withdrawn licences.</summary>
public partial class LicenceConcurrencyL6Tests
{
    private const string ListedId = "lic-listed";
    private static readonly DateTimeOffset ListIssued = new(DateTime.UtcNow.AddDays(-1));

    /// <summary>A listed licence is withdrawn; a newer list without it gives the plan back; an older one changes nothing.</summary>
    [Test]
    public async Task SignedWithdrawals_NewestListCountsAsync()
    {
        this.UsePlan(ListedId);
        Assert.That(await this.WeeklyAsync(this.SignWithdrawals(5, [ListedId])).ConfigureAwait(false), Is.True);
        Assert.Multiple(() =>
        {
            Assert.That(DeveloperHub.IsWithdrawn(DeveloperHub.LicenceFile), Is.True);
            Assert.That(LicensedPlayerLimit.ReevaluateAndEnforce(DateTime.UtcNow), Is.EqualTo(10));
            Assert.That(LicensedPlayerLimit.Reason, Is.EqualTo(EntitlementReason.Withdrawn));
            Assert.That(HubFeatureGate.Default.IsFeatureAllowed("fun_lucky_dupe_mode"), Is.False, "the host's own settings close too");
        });

        Assert.That(await this.WeeklyAsync(this.SignWithdrawals(4, [])).ConfigureAwait(false), Is.True, "an older list");
        Assert.That(await this.WeeklyAsync(this.SignWithdrawals(6, ["somebody-else"])).ConfigureAwait(false), Is.False, "a newer list");
        Assert.That(HubFeatureGate.Default.IsFeatureAllowed("fun_lucky_dupe_mode"), Is.True);
        Assert.That(LicensedPlayerLimit.ReevaluateAndEnforce(DateTime.UtcNow), Is.EqualTo(50));
    }

    /// <summary>With a signed list the unsigned word of the answer counts no more; without one it does, as before.</summary>
    /// <param name="hasList">Whether the server got a genuine list.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async Task SignedWithdrawals_ReplaceTheUnsignedWordAsync(bool hasList)
    {
        this.UsePlan(ListedId);
        if (hasList)
        {
            await this.WeeklyAsync(this.SignWithdrawals(5, [])).ConfigureAwait(false);
        }

        Assert.That(await this.WeeklyAsync(null, isRevoked: true).ConfigureAwait(false), Is.False);
        Assert.That(LicensedPlayerLimit.ReevaluateAndEnforce(DateTime.UtcNow), Is.EqualTo(50));
        Assert.That(DeveloperHub.ReadState().WithdrawnLicences, Is.Empty);
    }

    /// <summary>The first signed list without this licence ends an unsigned "revoked" from before; what the hub signed for the licence itself stays.</summary>
    /// <param name="isSigned">Whether the licence was withdrawn by a signed answer too.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async Task SignedWithdrawals_EndAnEarlierUnsignedWordAsync(bool isSigned)
    {
        this.UsePlan(ListedId);
        DeveloperHub.ChangeState(s => s.WithdrawnLicences.Add(ListedId)); // as an earlier version kept it
        Assert.That(await this.WeeklyAsync(null, isRevoked: true).ConfigureAwait(false), Is.True);
        if (isSigned)
        {
            DeveloperHub.ChangeState(s => (s.HeartbeatLicenceId, s.HeartbeatWithdrawnExtras) = (ListedId, true));
        }

        Assert.That(await this.WeeklyAsync(this.SignWithdrawals(6, [])).ConfigureAwait(false), Is.EqualTo(isSigned));
        Assert.That(LicensedPlayerLimit.ReevaluateAndEnforce(DateTime.UtcNow), Is.EqualTo(isSigned ? 10 : 50));
    }

    /// <summary>A list which isn't genuine or can't be read takes nothing from the host.</summary>
    [Test]
    public async Task SignedWithdrawals_NotGenuineChangesNothingAsync()
    {
        this.UsePlan(ListedId);
        var ownKey = this._hubPriv;
        this._hubPriv = new Ed25519PrivateKeyParameters(new SecureRandom());
        var foreign = this.SignWithdrawals(9, [ListedId]);
        this._hubPriv = ownKey;
        var licenceEnvelope = JsonNode.Parse(DeveloperHub.LicenceFile!);
        foreach (var document in new[] { foreign, this.SignWithdrawals(0, [ListedId]), licenceEnvelope, JsonNode.Parse("{}"), JsonValue.Create("text"), new JsonArray(), this.SignDocument("""{"v":1,"revision":9,"withdrawn":["lic-listed"]}"""), this.SignDocument("""{"v":2,"revision":9,"issued":"2026-12-22T00:00:00Z","withdrawn":["lic-listed"]}""") })
        {
            Assert.That(await this.WeeklyAsync(document).ConfigureAwait(false), Is.False, document!.ToJsonString());
            Assert.That(DeveloperHub.ReadState().WithdrawalList, Is.Null);
        }

        Assert.That(LicensedPlayerLimit.ReevaluateAndEnforce(DateTime.UtcNow), Is.EqualTo(50));
    }

    /// <summary>
    /// A paying host restores a save folder from the time when the plan was withdrawn. The hub confirms the plan, and it is in force at
    /// once, not only after the next weekly report. A confirmation from before the list doesn't help.
    /// </summary>
    /// <param name="hoursAfterList">When the hub confirmed the plan.</param>
    /// <param name="players">The limit expected.</param>
    [TestCase(1, 50)]
    [TestCase(-1, 10)]
    public async Task SignedWithdrawals_LaterConfirmationCountsAsync(int hoursAfterList, int players)
    {
        this.UsePlan(ListedId);
        await this.WeeklyAsync(this.SignWithdrawals(5, [ListedId])).ConfigureAwait(false);
        Assert.That(LicensedPlayerLimit.ReevaluateAndEnforce(DateTime.UtcNow), Is.EqualTo(10));

        await this.BeatAsync(ListedId, ListIssued.AddHours(hoursAfterList), revision: 7).ConfigureAwait(false);
        Assert.That(LicensedPlayerLimit.ReevaluateAndEnforce(DateTime.UtcNow), Is.EqualTo(players));
    }

    /// <summary>A free server isn't touched by the list.</summary>
    [Test]
    public async Task SignedWithdrawals_FreeServerAsync()
    {
        DeveloperHub.LicenceFile = null;
        LicensedPlayerLimit.ConfigureBuildIntegrity(() => IntegrityStatus.Ok);
        Assert.That(await this.WeeklyAsync(this.SignWithdrawals(5, [ListedId])).ConfigureAwait(false), Is.False);
        Assert.That(LicensedPlayerLimit.ReevaluateAndEnforce(DateTime.UtcNow), Is.EqualTo(10));
        Assert.That(LicensedPlayerLimit.Reason, Is.EqualTo(EntitlementReason.NoLicence));
    }

    private async Task<bool> WeeklyAsync(JsonNode? withdrawals, bool isRevoked = false)
    {
        var answer = new JsonObject { ["ok"] = true, ["revoked"] = isRevoked };
        if (withdrawals is not null)
        {
            answer["withdrawals"] = withdrawals.DeepClone();
        }

        using var client = new HttpClient(new RecordingHandler(HttpStatusCode.OK, answer.ToJsonString()));
        var sent = await DeveloperHub.SendWeeklyAsync(new JsonObject(), client).ConfigureAwait(false);
        Assert.That(sent.Ok, Is.True, sent.Error);
        return sent.Withdrawn;
    }

    private JsonNode SignWithdrawals(long revision, string[] ids)
        => this.SignDocument(new JsonObject
        {
            ["v"] = 1,
            ["revision"] = revision,
            ["issued"] = ListIssued.ToString("O"),
            ["withdrawn"] = new JsonArray(ids.Select(id => (JsonNode?)JsonValue.Create(id)).ToArray()),
        }.ToJsonString());

    private JsonNode SignDocument(string payloadJson)
    {
        var payload = Encoding.UTF8.GetBytes(payloadJson);
        var signer = new Ed25519Signer();
        signer.Init(true, this._hubPriv);
        signer.BlockUpdate(SignedHubDocument.WithdrawnLicences);
        signer.BlockUpdate(payload, 0, payload.Length);
        return new JsonObject { ["payload"] = Convert.ToBase64String(payload), ["signature"] = Convert.ToBase64String(signer.GenerateSignature()) };
    }
}
