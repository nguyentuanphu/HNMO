// <copyright file="HostLoginRenewalTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using HNMO.GameLogic;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Security.Core;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.OpenSsl;
using Org.BouncyCastle.Security;
using Org.BouncyCastle.X509;

/// <summary>The host sign-in renewal: the decision, the stored signed setting, and which realms may start.</summary>
[TestFixture]
[NonParallelizable]
public sealed class HostLoginRenewalTests
{
    private const string Machine = "0123456789abcdef";
    private static readonly DateTimeOffset Start = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly string[] AllRealms = [HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine, HnmoSeasonInstance.Arena, HnmoSeasonInstance.Classic];
    private Ed25519PrivateKeyParameters _key = null!;
    private string _save = null!;
    private string? _hubEnv;

    /// <summary>A key and a save folder of its own.</summary>
    [SetUp]
    public void SetUp()
    {
        this._hubEnv = Environment.GetEnvironmentVariable("HNMO_DEVELOPER_HUB");
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", "http://127.0.0.1:9");
        var generator = new Ed25519KeyPairGenerator();
        generator.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
        var pair = generator.GenerateKeyPair();
        using var text = new StringWriter();
        var pem = new PemWriter(text);
        pem.WriteObject(SubjectPublicKeyInfoFactory.CreateSubjectPublicKeyInfo(pair.Public));
        pem.Writer.Flush();
        this._key = (Ed25519PrivateKeyParameters)pair.Private;
        HostLoginRenewalStore.PolicyKeyForTests = Encoding.UTF8.GetBytes(text.ToString());
        HostLoginRenewalStore.LinkKeyForTests = HostLoginRenewalStore.PolicyKeyForTests;
        HostLoginRenewalStore.MachineIdForTests = Machine;
        this._save = Path.Combine(Path.GetTempPath(), "hnmo-host-login-" + Guid.NewGuid().ToString("N"), "save");
        Directory.CreateDirectory(this._save);
    }

    /// <summary>Restores.</summary>
    [TearDown]
    public void TearDown()
    {
        HostLoginRenewalStore.PolicyKeyForTests = null;
        HostLoginRenewalStore.LinkKeyForTests = null;
        HostLoginRenewalStore.MachineIdForTests = null;
        HostLoginRenewalStore.OverrideForTests = null;
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", this._hubEnv);
        Directory.Delete(Path.GetDirectoryName(this._save)!, true);
    }

    /// <summary>Every threshold, just before and just at.</summary>
    /// <param name="hours">The hours since the sign-in.</param>
    /// <param name="expected">The state.</param>
    [TestCase(0, HostLoginState.Active)]
    [TestCase((23 * 24) - 1, HostLoginState.Active)]
    [TestCase(23 * 24, HostLoginState.EarlyReminder)]
    [TestCase((30 * 24) - 1, HostLoginState.EarlyReminder)]
    [TestCase(30 * 24, HostLoginState.Reminder)]
    [TestCase((44 * 24) - 1, HostLoginState.Reminder)]
    [TestCase(44 * 24, HostLoginState.Restricted)]
    [TestCase((51 * 24) - 1, HostLoginState.Restricted)]
    [TestCase(51 * 24, HostLoginState.StartLocked)]
    [TestCase(400 * 24, HostLoginState.StartLocked)]
    public void EachThresholdHoldsAtItsDay(int hours, HostLoginState expected)
    {
        var status = HostLoginRenewal.Evaluate(Inputs(Start.AddHours(hours)));
        Assert.That(status.State, Is.EqualTo(expected));
        Assert.That(status.IsRestricted, Is.EqualTo(expected >= HostLoginState.Restricted));
        Assert.That(status.IsStartLocked, Is.EqualTo(expected == HostLoginState.StartLocked));
    }

    /// <summary>The Hub's own thresholds are used.</summary>
    [Test]
    public void TheHubsThresholdsAreUsed()
    {
        var claim = Claim() with { Days = new HostLoginDays(7, 14, 21, 28) };
        HostLoginState At(int day) => HostLoginRenewal.Evaluate(Inputs(Start.AddDays(day)) with { Claim = claim }).State;
        Assert.That(new[] { 6, 7, 14, 21, 28 }.Select(At), Is.EqualTo(Enum.GetValues<HostLoginState>()));
    }

    /// <summary>No rule: switched off, exempt, paid, no setting, no signed time, unsafe thresholds.</summary>
    [Test]
    public void NothingAppliesWithoutTheRule()
    {
        var late = Inputs(Start.AddDays(100));
        Assert.Multiple(() =>
        {
            Assert.That(HostLoginRenewal.Evaluate(late).State, Is.EqualTo(HostLoginState.StartLocked), "the control");
            foreach (var free in new[]
            {
                late with { Claim = null },
                late with { Claim = Claim() with { Enabled = false } },
                late with { Claim = Claim() with { Exempt = true } },
                late with { Claim = Claim() with { Paid = true } },
                late with { LocalPaidPlan = true },
                late with { SignedNowUtc = null },
                late with { Claim = Claim() with { Days = new HostLoginDays(1, 2, 3, 4) } },
            })
            {
                Assert.That(HostLoginRenewal.Evaluate(free), Is.EqualTo(HostLoginStatus.NotApplicable));
            }
        });
    }

    /// <summary>A sign-in gives a new period, wherever it is known from.</summary>
    [Test]
    public void ASignInStartsANewPeriod()
    {
        var late = Inputs(Start.AddDays(60));
        Assert.That(HostLoginRenewal.Evaluate(late with { SignedInAtUtc = Start.AddDays(59) }).State, Is.EqualTo(HostLoginState.Active));
        Assert.That(HostLoginRenewal.Evaluate(late with { Claim = Claim() with { SignedInAt = Start.AddDays(59) } }).State, Is.EqualTo(HostLoginState.Active));
        Assert.That(HostLoginRenewal.Evaluate(late with { SignedInAtUtc = Start.AddDays(-9) }).DaysUsed, Is.EqualTo(60), "an older sign-in changes nothing");
    }

    /// <summary>Days without the Hub are not counted, and overlapping ones only once.</summary>
    [Test]
    public void DaysWithoutTheHubAreNotCounted()
    {
        var status = HostLoginRenewal.Evaluate(Inputs(Start.AddDays(55)) with
        {
            Outages =
            [
                new HubOutage(Start.AddDays(20), Start.AddDays(28)),
                new HubOutage(Start.AddDays(10), Start.AddDays(25)),
                new HubOutage(Start.AddDays(-5), Start.AddDays(-1)),
            ],
        });
        Assert.That(status.DaysUsed, Is.EqualTo(55 - 18));
        Assert.That(status.State, Is.EqualTo(HostLoginState.Reminder));
    }

    /// <summary>While the Hub is unreachable for long, only the reminder stays: the host could not sign in.</summary>
    [Test]
    public void ALongOutageLeavesOnlyTheReminder()
    {
        Assert.That(HostLoginRenewal.Evaluate(Inputs(Start.AddDays(60)) with { HubUnreachablePastGrace = true }).State, Is.EqualTo(HostLoginState.Reminder));
        Assert.That(HostLoginRenewal.Evaluate(Inputs(Start.AddDays(25)) with { HubUnreachablePastGrace = true }).State, Is.EqualTo(HostLoginState.EarlyReminder));
    }

    /// <summary>An outage is kept once it ends, within the Hub's signed times; a hiccup is not one.</summary>
    [Test]
    public void AnEndedOutageIsKeptWithinTheSignedTimes()
    {
        var now = Start.AddDays(10);
        var one = HostLoginRenewal.CloseOutage(null, now.AddDays(-3), now, now, Start);
        Assert.That(one, Is.EqualTo(new[] { new HubOutage(now.AddDays(-3), now) }));
        Assert.That(HostLoginRenewal.CloseOutage(null, now.AddDays(-30), now, now, Start.AddDays(4)).Single().FromUtc, Is.EqualTo(Start.AddDays(4)));
        Assert.That(HostLoginRenewal.CloseOutage(one, now.AddDays(-1), now, now, Start), Is.SameAs(one), "already counted");
        Assert.That(HostLoginRenewal.CloseOutage(null, now.AddMinutes(-20), now, now, Start), Is.Empty);
        Assert.That(HostLoginRenewal.CloseOutage(null, null, now, now, Start), Is.Empty);

        IReadOnlyList<HubOutage> many = [];
        for (var i = 1; i <= HostLoginRenewal.MaximumOutages + 5; i++)
        {
            many = HostLoginRenewal.CloseOutage(many, Start.AddDays(i).AddHours(-2), Start.AddDays(i), Start.AddDays(i), Start);
        }

        Assert.That(many, Has.Count.EqualTo(HostLoginRenewal.MaximumOutages));
        Assert.That(many[^1].ToUtc, Is.EqualTo(Start.AddDays(HostLoginRenewal.MaximumOutages + 5)));
    }

    /// <summary>The stored signed setting decides, whatever this computer's clock says.</summary>
    /// <param name="clockDays">This computer's clock, in days from the Hub's.</param>
    [TestCase(0)]
    [TestCase(-3650)]
    [TestCase(-60)]
    [TestCase(365)]
    public void ThisComputersClockDoesNotChangeTheCount(int clockDays)
    {
        this.WriteState(this.Policy(Start.AddDays(45)));
        var status = HostLoginRenewalStore.Read(this._save, Start.AddDays(45 + clockDays));
        Assert.That(status.State, Is.EqualTo(HostLoginState.Restricted));
        Assert.That(status.DaysUsed, Is.EqualTo(45));
        Assert.That(HostLoginRenewalStore.ReadSignedTime(this._save), Is.EqualTo(Start.AddDays(45)));
    }

    /// <summary>The state survives a restart in every state: it is read from the save folder each time.</summary>
    /// <param name="day">The day.</param>
    /// <param name="expected">The state.</param>
    [TestCase(1, HostLoginState.Active)]
    [TestCase(23, HostLoginState.EarlyReminder)]
    [TestCase(30, HostLoginState.Reminder)]
    [TestCase(44, HostLoginState.Restricted)]
    [TestCase(51, HostLoginState.StartLocked)]
    public void ARestartKeepsTheState(int day, HostLoginState expected)
    {
        this.WriteState(this.Policy(Start.AddDays(day)));
        Assert.That(HostLoginRenewalStore.Read(this._save).State, Is.EqualTo(expected));
        Assert.That(HostLoginRenewalStore.Read(this._save).State, Is.EqualTo(expected));
    }

    /// <summary>Nothing readable, nothing signed, or a bad setting: nobody is locked out.</summary>
    [Test]
    public void UnreadableOrUnsignedDataLocksNobodyOut()
    {
        Assert.That(HostLoginRenewalStore.Read(null), Is.EqualTo(HostLoginStatus.NotApplicable));
        Assert.That(HostLoginRenewalStore.Read(this._save), Is.EqualTo(HostLoginStatus.NotApplicable), "no file");
        var file = Path.Combine(this._save, HubFolderLimits.StateFileName);
        foreach (var broken in new[] { string.Empty, "{", "[]", "null", "{}", "{\"FeaturePolicy\":7}", "{\"FeaturePolicy\":{\"issuedAt\":\"x\"}}" })
        {
            File.WriteAllText(file, broken);
            Assert.That(HostLoginRenewalStore.Read(this._save), Is.EqualTo(HostLoginStatus.NotApplicable), broken);
        }

        var good = this.Policy(Start.AddDays(60));
        this.WriteState(good);
        Assert.That(HostLoginRenewalStore.Read(this._save).IsStartLocked, Is.True, "the control");

        this.WriteState(this.Policy(Start.AddDays(60), machine: "another-computer"));
        Assert.That(HostLoginRenewalStore.Read(this._save), Is.EqualTo(HostLoginStatus.NotApplicable), "another computer");
        this.WriteState(this.Policy(Start.AddDays(60), claim: null));
        Assert.That(HostLoginRenewalStore.Read(this._save), Is.EqualTo(HostLoginStatus.NotApplicable), "the Hub sent no setting");
        this.WriteState(this.Policy(Start.AddDays(60), claim: new JsonObject { ["enabled"] = true }));
        Assert.That(HostLoginRenewalStore.Read(this._save), Is.EqualTo(HostLoginStatus.NotApplicable), "malformed");
        this.WriteState(this.Policy(Start.AddDays(60), claim: ClaimJson(lockDay: 45)));
        Assert.That(HostLoginRenewalStore.Read(this._save), Is.EqualTo(HostLoginStatus.NotApplicable), "a step under 7 days");
        this.WriteState(this.Policy(Start.AddDays(60), claim: ClaimJson(exempt: true)));
        Assert.That(HostLoginRenewalStore.Read(this._save), Is.EqualTo(HostLoginStatus.NotApplicable), "exempt");
        this.WriteState(this.Policy(Start.AddDays(60), claim: ClaimJson(paid: true)));
        Assert.That(HostLoginRenewalStore.Read(this._save), Is.EqualTo(HostLoginStatus.NotApplicable), "a paid plan");

        good["signature"] = Convert.ToBase64String(new byte[64]);
        this.WriteState(good);
        Assert.That(HostLoginRenewalStore.Read(this._save), Is.EqualTo(HostLoginStatus.NotApplicable), "not signed by the Hub");
    }

    /// <summary>A malformed setting never makes the rest of the policy invalid.</summary>
    [Test]
    public void AMalformedSettingKeepsThePolicy()
    {
        var policy = this.Policy(Start, claim: new JsonObject { ["enabled"] = "yes" });
        var result = FeaturePolicyVerifier.Verify(JsonSerializer.SerializeToUtf8Bytes(policy), HostLoginRenewalStore.PolicyKeyForTests!, Machine, Start, 0, null);
        Assert.That(result.IsValid, Is.True, result.ToString());
        Assert.That(result.Claims!.HostLogin, Is.Null);
    }

    /// <summary>The signed account link says when the host signed in, so a renewal counts at once, even before the next policy.</summary>
    [Test]
    public void TheSignedAccountLinkRenews()
    {
        this.WriteState(this.Policy(Start.AddDays(60)), this.Link(Start.AddDays(60), Start.AddDays(60)));
        Assert.That(HostLoginRenewalStore.Read(this._save).State, Is.EqualTo(HostLoginState.Active));

        this.WriteState(this.Policy(Start.AddDays(60)), this.Link(Start.AddDays(60), Start));
        Assert.That(HostLoginRenewalStore.Read(this._save).IsStartLocked, Is.True, "a refreshed link is not a sign-in");
        this.WriteState(this.Policy(Start.AddDays(60)), this.Link(Start.AddDays(60), null));
        Assert.That(HostLoginRenewalStore.Read(this._save).IsStartLocked, Is.True, "an old link without the time");
        var forged = this.Link(Start.AddDays(60), Start.AddDays(60));
        forged["Signature"] = Convert.ToBase64String(new byte[64]);
        this.WriteState(this.Policy(Start.AddDays(60)), forged);
        Assert.That(HostLoginRenewalStore.Read(this._save).IsStartLocked, Is.True);
    }

    /// <summary>The launcher's side of an ended outage gives the days back; a long open one leaves only the reminder.</summary>
    [Test]
    public void TheStoredOutagesCount()
    {
        this.WriteState(this.Policy(Start.AddDays(50)));
        var file = Path.Combine(this._save, HubFolderLimits.StateFileName);
        var state = JsonNode.Parse(File.ReadAllText(file))!.AsObject();
        state["FirstHubUnreachableUtc"] = Start.AddDays(40).ToString("O");
        File.WriteAllText(file, state.ToJsonString());
        Assert.That(HostLoginRenewalStore.Read(this._save, Start.AddDays(50)).State, Is.EqualTo(HostLoginState.Restricted), "10 days");
        Assert.That(HostLoginRenewalStore.Read(this._save, Start.AddDays(54)).State, Is.EqualTo(HostLoginState.Reminder), "14 days");

        HostLoginRenewalStore.CloseOutage(state, Start.AddDays(50), Start.AddDays(50), Start.AddDays(39).ToString("O"));
        File.WriteAllText(file, state.ToJsonString());
        var after = HostLoginRenewalStore.Read(this._save, Start.AddDays(50));
        Assert.That(after.DaysUsed, Is.EqualTo(40));
        Assert.That(after.State, Is.EqualTo(HostLoginState.Reminder));
        Assert.That(state["FirstHubUnreachableUtc"], Is.Null);
    }

    /// <summary>Restricted: any one realm may start, a second one and the Arena not; what runs is never touched.</summary>
    [Test]
    public void RestrictedStartsOneRealm()
    {
        var restricted = Status(HostLoginState.Restricted);
        var all = new HostSettings { SeasonSixEnabled = true, SeasonNineEnabled = true, ArenaEnabled = true, ClassicEnabled = true };
        var allowed = new SeasonAdmissionDecision(true, string.Empty, string.Empty, string.Empty);
        foreach (var realm in AllRealms)
        {
            var alone = SeasonAdmissionService.ApplyHostLogin(allowed, all, realm, new HashSet<string>(), restricted);
            Assert.That(alone.Allowed, Is.EqualTo(realm != HnmoSeasonInstance.Arena), realm);
            var second = SeasonAdmissionService.ApplyHostLogin(allowed, all, realm, new HashSet<string> { realm == HnmoSeasonInstance.Classic ? HnmoSeasonInstance.SeasonSix : HnmoSeasonInstance.Classic }, restricted);
            Assert.That(second.ReasonKey, Is.EqualTo(SeasonAdmissionRules.HostLoginOneRealmErrorKey), realm);
            Assert.That(SeasonAdmissionService.ApplyHostLogin(allowed, all, realm, new HashSet<string>(), Status(HostLoginState.Reminder)).Allowed, Is.True, realm);
        }
    }

    /// <summary>Start lock: no realm starts, but the boot still brings up the primary one's program with the admin panel.</summary>
    /// <param name="s6">Season 6.3 on.</param>
    /// <param name="s9">Season 9 on.</param>
    /// <param name="arena">Arena on.</param>
    /// <param name="classic">Classic on.</param>
    /// <param name="primary">The realm whose admin panel comes up.</param>
    [TestCase(true, true, true, true, HnmoSeasonInstance.SeasonSix)]
    [TestCase(true, false, false, false, HnmoSeasonInstance.SeasonSix)]
    [TestCase(false, true, false, false, HnmoSeasonInstance.SeasonNine)]
    [TestCase(false, false, false, true, HnmoSeasonInstance.Classic)]
    public void TheStartLockKeepsTheAdminPanel(bool s6, bool s9, bool arena, bool classic, string primary)
    {
        var settings = new HostSettings { SeasonSixEnabled = s6, SeasonNineEnabled = s9, ArenaEnabled = arena, ClassicEnabled = classic };
        var allowed = new SeasonAdmissionDecision(true, string.Empty, string.Empty, string.Empty);
        var plan = new SeasonAdmissionBootPlan(allowed, new HashSet<string>(HnmoSeasonInstance.EnabledPlayableSeasons(settings), StringComparer.OrdinalIgnoreCase));
        var locked = SeasonAdmissionService.ApplyHostLogin(plan, settings, Status(HostLoginState.StartLocked));
        Assert.That(locked.PermittedSeasons, Is.EqualTo(new[] { primary }));
        Assert.That(locked.Decision.ReasonKey, Is.EqualTo(SeasonAdmissionRules.HostLoginRequiredErrorKey));
        Assert.That(locked.Decision.ReasonEn, Is.Not.Empty.And.Not.EqualTo(locked.Decision.ReasonVi));

        foreach (var realm in AllRealms)
        {
            var start = SeasonAdmissionService.ApplyHostLogin(allowed, settings, realm, new HashSet<string>(), Status(HostLoginState.StartLocked));
            Assert.That(start.ReasonKey, Is.EqualTo(SeasonAdmissionRules.HostLoginRequiredErrorKey), realm);
        }

        var restricted = SeasonAdmissionService.ApplyHostLogin(plan, settings, Status(HostLoginState.Restricted));
        Assert.That(restricted.PermittedSeasons, Is.EqualTo(new[] { primary }));
        foreach (var state in new[] { HostLoginState.Active, HostLoginState.EarlyReminder, HostLoginState.Reminder })
        {
            Assert.That(SeasonAdmissionService.ApplyHostLogin(plan, settings, Status(state)), Is.SameAs(plan), state.ToString());
        }
    }

    /// <summary>Every message is there in both languages, short enough for the game where it is shown there.</summary>
    [Test]
    public void EveryMessageHasBothLanguages()
    {
        foreach (var state in Enum.GetValues<HostLoginState>())
        {
            var (en, vi) = HostLoginMessages.ForAdminPanel(Status(state));
            Assert.That(en, Is.Not.Empty.And.Not.EqualTo(vi));
            var (gmEn, gmVi) = HostLoginMessages.ForGameMaster(Status(state));
            Assert.That(new[] { gmEn, gmVi, HostLoginMessages.PausedEn, HostLoginMessages.PausedVi, HostLoginMessages.PlayerEn, HostLoginMessages.PlayerVi }, Has.All.Length.LessThanOrEqualTo(125));
        }
    }

    /// <summary>Gets a status in a state.</summary>
    /// <param name="state">The state.</param>
    /// <returns>The status.</returns>
    internal static HostLoginStatus Status(HostLoginState state) => new(
        state,
        true,
        state switch { HostLoginState.StartLocked => 51, HostLoginState.Restricted => 44, HostLoginState.Reminder => 30, HostLoginState.EarlyReminder => 23, _ => 1 },
        HostLoginDays.Default);

    private static HostLoginClaim Claim() => new(true, false, false, Start, null, HostLoginDays.Default);

    private static HostLoginInputs Inputs(DateTimeOffset now) => new(Claim(), now, null, null, false, false);

    private static JsonObject ClaimJson(bool exempt = false, bool paid = false, int lockDay = 51) => new()
    {
        ["enabled"] = true,
        ["exempt"] = exempt,
        ["paid"] = paid,
        ["countFrom"] = Start.ToString("O"),
        ["signedInAt"] = null,
        ["days"] = new JsonObject { ["early"] = 23, ["remind"] = 30, ["restrict"] = 44, ["lock"] = lockDay },
    };

    private JsonObject Policy(DateTimeOffset issuedAt, string machine = Machine) => this.Policy(issuedAt, ClaimJson(), machine);

    private JsonObject Policy(DateTimeOffset issuedAt, JsonObject? claim, string machine = Machine)
    {
        var payload = new JsonObject
        {
            ["version"] = 1,
            ["machine"] = machine,
            ["enforceFeatureGates"] = false,
            ["globalDisable"] = new JsonArray(),
            ["enabledFeatures"] = new JsonArray(),
            ["disabledFeatures"] = new JsonArray(),
            ["revision"] = 7,
            ["issuedAt"] = issuedAt.ToString("O"),
            ["expiresAt"] = issuedAt.AddDays(14).ToString("O"),
        };
        if (claim is not null)
        {
            payload["hostLogin"] = claim;
        }

        var bytes = Encoding.UTF8.GetBytes(payload.ToJsonString());
        var envelope = payload.DeepClone().AsObject();
        envelope["payload"] = Convert.ToBase64String(bytes);
        envelope["signature"] = this.Sign(FeaturePolicyVerifier.FeaturePolicyDomainPrefix.ToArray(), bytes);
        return envelope;
    }

    private JsonObject Link(DateTimeOffset issuedAt, DateTimeOffset? signedInAt)
    {
        var claims = new JsonObject
        {
            ["v"] = 1,
            ["iss"] = "hnmo-hub",
            ["accountId"] = "acc_google_01",
            ["maskedEmail"] = "ho***@example.com",
            ["authMethods"] = new JsonArray("google"),
            ["machine"] = Machine,
            ["folder"] = "folder0011223344",
            ["rev"] = 1,
            ["issuedAtUtc"] = issuedAt.ToString("O"),
            ["expiresAtUtc"] = issuedAt.AddDays(30).ToString("O"),
            ["unlimitedSeasons"] = true,
        };
        if (signedInAt is { } at)
        {
            claims["signedInAtUtc"] = at.ToString("O");
        }

        var bytes = Encoding.UTF8.GetBytes(claims.ToJsonString());
        return new JsonObject { ["Payload"] = Convert.ToBase64String(bytes), ["Signature"] = this.Sign(Encoding.UTF8.GetBytes("HNMO-HOST-LINK-V1\n"), bytes) };
    }

    private string Sign(byte[] prefix, byte[] payload)
    {
        var signer = new Ed25519Signer();
        signer.Init(true, this._key);
        signer.BlockUpdate(prefix, 0, prefix.Length);
        signer.BlockUpdate(payload, 0, payload.Length);
        return Convert.ToBase64String(signer.GenerateSignature());
    }

    private void WriteState(JsonObject policy, JsonObject? link = null)
    {
        var state = new JsonObject { ["FeaturePolicy"] = policy.DeepClone() };
        if (link is not null)
        {
            state[HostAccountLinkStore.LinkPropertyName] = link.DeepClone();
        }

        File.WriteAllText(Path.Combine(this._save, HubFolderLimits.StateFileName), state.ToJsonString());
    }
}
