// <copyright file="SignedHostSwitchesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using HNMO.GameLogic;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Security.Core;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.Security;
using Org.BouncyCastle.X509;

/// <summary>Tests for the switches of a host's functions which the Hub sends in its signed policy.</summary>
[TestFixture]
[NonParallelizable]
public class SignedHostSwitchesTests
{
    private const string Rules = """
        {
          "offline": { "features": { "cash-shop": true, "gifts": false, "a-function-of-later": false }, "players": 5, "bots": 0 },
          "linked": { "features": { "live-view": false } },
          "host": { "features": { "vip": true, "castle-siege": false } }
        }
        """;

    private static readonly DateTimeOffset Now = new(2027, 1, 10, 12, 0, 0, TimeSpan.Zero);

    private readonly Ed25519PrivateKeyParameters _key = NewKey();
    private string _folder = string.Empty;
    private (string? StateFile, string FolderCode, string MachineId, string LegacyMachineId) _before;

    /// <summary>Gives every test its own save folder and key.</summary>
    [SetUp]
    public void SetUp()
    {
        this._folder = Directory.CreateTempSubdirectory("hnmo-host-switches-").FullName;
        this._before = (DeveloperHub.StateFile, DeveloperHub.FolderCode, DeveloperHub.MachineId, DeveloperHub.LegacyMachineId);
        DeveloperHub.StateFile = Path.Combine(this._folder, "developer-hub.json");
        DeveloperHub.FolderCode = "TESTFOLDER";
        DeveloperHub.MachineId = HostMachineIdentity.MachineId;
        DeveloperHub.LegacyMachineId = string.Empty;
        LicenceHighWaterStore.StoreDirectoryOverrideForTests = Path.Combine(this._folder, "records");
        LicenceHighWaterStore.ClearReadCache();
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(Pem(this._key));
        SavedHostRules.PublicKeyForTests = Pem(this._key);
        SavedHostRules.LinkStatusForTests = _ => new HostHubLinkStatus(false, null, null, [], null, "Not linked");
        SavedHostRules.Forget();
    }

    /// <summary>Puts everything back.</summary>
    [TearDown]
    public void TearDown()
    {
        SavedHostRules.PublicKeyForTests = null;
        SavedHostRules.LinkStatusForTests = null;
        SavedHostRules.Forget();
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(null);
        LicenceHighWaterStore.StoreDirectoryOverrideForTests = null;
        LicenceHighWaterStore.ClearReadCache();
        (DeveloperHub.StateFile, DeveloperHub.FolderCode, DeveloperHub.MachineId, DeveloperHub.LegacyMachineId) = this._before;
        Directory.Delete(this._folder, true);
    }

    /// <summary>
    /// The game server and the launcher follow the switches, also long after the policy ran out: a server without contact
    /// to the Hub keeps the last ones.
    /// </summary>
    /// <param name="days">The days since the policy was made.</param>
    [TestCase(1)]
    [TestCase(400)]
    public void ServerAndLauncherFollowTheHub(int days)
    {
        DeveloperHub.NoteHostRulesStart(Now, wasInUse: false);
        DeveloperHub.ChangeState(s => s.FeaturePolicy = this.Policy(HostMachineIdentity.MachineId, Rules));
        var at = Now.AddDays(days);

        foreach (var rules in new[] { DeveloperHub.EvaluateHostRules(at), SavedHostRules.Read(this._folder, at) })
        {
            Assert.That(rules.IsAllowed(HostFeatureKeys.CashShop), Is.True, "on for all offline hosts");
            Assert.That(rules.IsAllowed(HostFeatureKeys.Gifts), Is.False, "off for all offline hosts");
            Assert.That(rules.IsAllowed(HostFeatureKeys.Vip), Is.True, "on for this host");
            Assert.That(rules.IsAllowed(HostFeatureKeys.CastleSiege), Is.False, "off for this host");
            Assert.That(rules.IsAllowed(HostFeatureKeys.Bank), Is.False, "not switched: the default");
            Assert.That(rules.PlayerLimit, Is.EqualTo(5));
            Assert.That(rules.BotLimit, Is.Zero);
        }
    }

    /// <summary>A host with a linked account gets the switches of its own kind.</summary>
    [Test]
    public void LinkedHostHasItsOwnSwitches()
    {
        var switches = SignedHostSwitches.Read(this.Policy("0123456789ABCDEF", Rules), "0123456789ABCDEF", null, Pem(this._key));
        var rules = SignedHostSwitches.ToRules(true, null, Now, switches);

        Assert.That(rules.IsAllowed(HostFeatureKeys.LiveView), Is.False);
        Assert.That(rules.IsAllowed(HostFeatureKeys.Gifts), Is.True, "this switch is for offline hosts");
        Assert.That(rules.IsAllowed(HostFeatureKeys.CastleSiege), Is.False, "the switch of the single host counts for both kinds");
        Assert.That(rules.PlayerLimit, Is.Null, "the licence decides");
    }

    /// <summary>A policy of somebody else, for another computer, or changed by hand counts as none.</summary>
    [Test]
    public void OnlyThePolicyOfTheHubForThisComputerCounts()
    {
        const string machine = "0123456789ABCDEF";
        var good = this.Policy(machine, Rules);
        Assert.That(SignedHostSwitches.Read(good, machine, null, Pem(this._key))?.Host, Is.Not.Null);

        Assert.That(SignedHostSwitches.Read(null, machine, null, Pem(this._key)), Is.Null);
        Assert.That(SignedHostSwitches.Read(good, "FEDCBA9876543210", null, Pem(this._key)), Is.Null);
        Assert.That(SignedHostSwitches.Read(good, machine, null, Pem(NewKey())), Is.Null);
        var changed = good.DeepClone().AsObject();
        changed["payload"] = Convert.ToBase64String(Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(Convert.FromBase64String((string)good["payload"]!)).Replace("\"players\":5", "\"players\":9")));
        Assert.That(SignedHostSwitches.Read(changed, machine, null, Pem(this._key)), Is.Null);
    }

    /// <summary>A policy of a Hub without these switches still counts; one with values which can't be is refused.</summary>
    /// <param name="hostRules">The switches.</param>
    /// <param name="isValid">Whether the policy is accepted.</param>
    [TestCase(null, true)]
    [TestCase("null", true)]
    [TestCase("{}", true)]
    [TestCase("[]", false)]
    [TestCase("""{"offline":{"players":-1}}""", false)]
    [TestCase("""{"offline":{"bots":"10"}}""", false)]
    [TestCase("""{"host":{"features":{"vip":"yes"}}}""", false)]
    public void PolicyIsChecked(string? hostRules, bool isValid)
    {
        const string machine = "0123456789ABCDEF";
        var json = Encoding.UTF8.GetBytes(this.Policy(machine, hostRules).ToJsonString());
        Assert.That(FeaturePolicyVerifier.Verify(json, Pem(this._key), machine, Now).IsValid, Is.EqualTo(isValid));
    }

    private static Ed25519PrivateKeyParameters NewKey()
    {
        var generator = new Ed25519KeyPairGenerator();
        generator.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
        return (Ed25519PrivateKeyParameters)generator.GenerateKeyPair().Private;
    }

    private static byte[] Pem(Ed25519PrivateKeyParameters key)
    {
        var der = SubjectPublicKeyInfoFactory.CreateSubjectPublicKeyInfo(key.GeneratePublicKey()).GetDerEncoded();
        return Encoding.ASCII.GetBytes($"-----BEGIN PUBLIC KEY-----\n{Convert.ToBase64String(der)}\n-----END PUBLIC KEY-----\n");
    }

    private JsonObject Policy(string machine, string? hostRules)
    {
        var claims = new JsonObject
        {
            ["version"] = 1,
            ["machine"] = machine,
            ["enforceFeatureGates"] = false,
            ["globalDisable"] = new JsonArray(),
            ["enabledFeatures"] = new JsonArray(),
            ["disabledFeatures"] = new JsonArray(),
            ["revision"] = 1,
            ["issuedAt"] = Now.ToString("O"),
            ["expiresAt"] = Now.AddDays(14).ToString("O"),
        };
        if (hostRules is not null)
        {
            claims["hostRules"] = JsonNode.Parse(hostRules);
        }

        var payload = Encoding.UTF8.GetBytes(claims.ToJsonString());
        byte[] input = [.. FeaturePolicyVerifier.FeaturePolicyDomainPrefix, .. payload];
        var signer = new Ed25519Signer();
        signer.Init(true, this._key);
        signer.BlockUpdate(input, 0, input.Length);
        claims["payload"] = Convert.ToBase64String(payload);
        claims["signature"] = Convert.ToBase64String(signer.GenerateSignature());
        return claims;
    }
}
