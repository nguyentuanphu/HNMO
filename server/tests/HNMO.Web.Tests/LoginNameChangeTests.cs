// <copyright file="LoginNameChangeTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Text.Json.Nodes;
using HNMO.Persistence.LoginNames;

/// <summary>A new login name in the texts, keys and JSON of the saved states (i404).</summary>
[TestFixture]
public sealed class LoginNameChangeTests
{
    private const string Old = "MiXed";
    private const string New = "FreshOne";

    /// <summary>
    /// Every place of every state gets the new name, in the letters of that place. Once more changes nothing, and the way
    /// back gives what was there before.
    /// </summary>
    /// <param name="state">The state.</param>
    [TestCaseSource(nameof(States))]
    public void EveryPlaceChanges(LoginNameState state)
    {
        foreach (var place in state.Places)
        {
            var json = Sample(place, Old, "other");
            var before = json.ToJsonString();
            var expected = place.Use is LoginNameUse.History or LoginNameUse.Reserved ? before : Sample(place, New, "other").ToJsonString();
            var only = new LoginNameState(state.Key, place);
            var change = new LoginNameChange(Old, New);
            Assert.Multiple(() =>
            {
                Assert.That(change.Rename(json, only), Is.EqualTo(expected != before), place.Path);
                Assert.That(json.ToJsonString(), Is.EqualTo(expected), place.Path);
                Assert.That(change.Rename(json, only), Is.False, place.Path);
                Assert.That(change.Kept, Is.Empty);
                Assert.That(change.Reverse().Rename(json, only), Is.EqualTo(expected != before), place.Path);
                Assert.That(json.ToJsonString(), Is.EqualTo(before), place.Path);
            });
        }
    }

    /// <summary>The new name is found where it belongs to an account, so nobody gets what another one left.</summary>
    /// <param name="state">The state.</param>
    [TestCaseSource(nameof(States))]
    public void TakenNameIsFound(LoginNameState state)
    {
        foreach (var place in state.Places)
        {
            var found = new LoginNameChange(Old, New).FindNewName(Sample(place, New, "other"), new LoginNameState(state.Key, place));
            Assert.That(found.Count > 0, Is.EqualTo(place.Use is LoginNameUse.Owned or LoginNameUse.Reserved), place.Path);
        }
    }

    /// <summary>Every known reference changes, and names which only begin or end like it stay.</summary>
    /// <param name="reference">The reference, with the name as <c>@</c>.</param>
    /// <param name="isLower">Whether it has the name in small letters.</param>
    [TestCase("welcome-@", true)]
    [TestCase("giftcode:TET2027:a:@", true)]
    [TestCase("giftcode:TET2027:a:@:goods", true)]
    [TestCase("hnmo-community:discord:@", true)]
    [TestCase("hnmo-community:zalo:@", true)]
    [TestCase("hnmo-community:event:mid:autumn:code:@", true)]
    [TestCase("topup-milestone:@:step:1", true)]
    [TestCase("online:@:2026-12-23:4", false)]
    [TestCase("calendar:@:2026-12:23", false)]
    [TestCase("invite:@:friend", false)]
    [TestCase("invite:friend:@", false)]
    [TestCase("invited:@", false)]
    [TestCase("lucky:2026-12-23:7:@", false)]
    [TestCase("hnmo-extra-vault:@:0f0f", false)]
    [TestCase("leftover-ex:@:offer:0f0f", false)]
    [TestCase("s9-acheron-20261223-1-@", false)]
    [TestCase("s9-arca-20261223-@", false)]
    [TestCase("s9-ccs-badge-20261223-@", false)]
    [TestCase("s9-tsquare-20261223-@", false)]
    [TestCase("findgm:run:1:@", false)]
    public void ReferencesChange(string reference, bool isLower)
    {
        var change = new LoginNameChange(Old, New);
        string With(string name) => reference.Replace("@", isLower ? name.ToLowerInvariant() : name, StringComparison.Ordinal);
        Assert.Multiple(() =>
        {
            Assert.That(change.RenameReference(With(Old)), Is.EqualTo(With(New)));
            Assert.That(change.RenameReference(With(New)), Is.Null);
            Assert.That(change.RenameReference(With("x" + Old)), Is.Null);
            Assert.That(change.RenameReference(With(Old + "x")), Is.Null);
            Assert.That(change.ChangedReferences, Is.EqualTo(new Dictionary<string, string> { [With(Old)] = With(New) }));
        });
    }

    /// <summary>References without a login name stay, also when an id in them is written like the name.</summary>
    /// <param name="reference">The reference.</param>
    [TestCase("giftcode:mixed:a:other")]
    [TestCase("giftcode:mixed:c:mixed")]
    [TestCase("topup:casso:mixed")]
    [TestCase("mission:mixed:1")]
    [TestCase("hnmo-community:event:mixed:code:other")]
    [TestCase("online:other:2026-12-23:mixed")]
    [TestCase("lucky:mixed:7:other")]
    [TestCase("mixed")]
    public void OtherReferencesStay(string reference) => Assert.That(new LoginNameChange(Old, New).RenameReference(reference), Is.Null);

    /// <summary>A name with the letters which separate the parts, as an admin can give it.</summary>
    [Test]
    public void NameWithSeparators()
    {
        var change = new LoginNameChange("a-b:c", "plain");
        Assert.Multiple(() =>
        {
            Assert.That(change.RenameReference("welcome-a-b:c"), Is.EqualTo("welcome-plain"));
            Assert.That(change.RenameReference("s9-arca-1-a-b:c"), Is.EqualTo("s9-arca-1-plain"));
            Assert.That(change.RenameRowKey("a-b:c:3", LoginNameStates.Find("multiVault.storage")!), Is.EqualTo("plain:3"));
            Assert.That(change.Reverse().RenameReference("welcome-plain"), Is.EqualTo("welcome-a-b:c"));
        });
    }

    /// <summary>The keys of the rows, each written its own way.</summary>
    /// <param name="feature">The feature.</param>
    /// <param name="key">The key of the row.</param>
    /// <param name="expected">The key afterwards; <c>null</c>, if it stays.</param>
    [TestCase("itemStacks.account", "MiXed", "FreshOne")]
    [TestCase("itemStacks.account", "mixed", "FreshOne")]
    [TestCase("community.account", "mixed", "freshone")]
    [TestCase("multiVault.storage", "MiXed:2", "FreshOne:2")]
    [TestCase("onboarding.claim", "account|mixed", "account|freshone")]
    [TestCase("onboarding.claim", "mixed|other", null)]
    [TestCase("storage.overflow.items", "mixed|hero|vault", "freshone|hero|vault")]
    [TestCase("storage.overflow.items", "other|mixed|vault", null)]
    [TestCase("liveViewHistory", "mixed|hero", "freshone|hero")]
    [TestCase("liveViewHistory", "other|mixed", null)]
    [TestCase("accountSafety.login", "mixed|0001|abc", "freshone|0001|abc")]
    [TestCase("accounts.purgedTombstones", "mixed", null)]
    [TestCase("missions.char", "mixed", null)]
    public void RowKeys(string feature, string key, string? expected)
        => Assert.That(new LoginNameChange(Old, New).RenameRowKey(key, LoginNameStates.Find(feature)!), Is.EqualTo(expected));

    /// <summary>Who switched the website's counting off stays uncounted.</summary>
    [Test]
    public void HashedRowKey()
    {
        var state = LoginNameStates.Find("websiteTracker.optOut")!;
        var change = new LoginNameChange(Old, New);
        var key = HNMO.Web.AdminPanel.API.WebsiteTrackerPrivacyStore.Key("mixed");
        var renamed = change.RenameRowKey(key, state);
        Assert.That(renamed, Is.EqualTo(HNMO.Web.AdminPanel.API.WebsiteTrackerPrivacyStore.Key("freshone")));
        Assert.That(change.HasNewName(renamed!, state), Is.True);
        Assert.That(change.Reverse().RenameRowKey(renamed!, state), Is.EqualTo(key));
    }

    /// <summary>One name in two spellings: the account's own spelling moves, the other one is left and told.</summary>
    [Test]
    public void SecondSpellingStays()
    {
        var json = JsonNode.Parse("""{"Accounts":{"MIXED":1,"MiXed":2}}""");
        var change = new LoginNameChange(Old, New);
        Assert.That(change.Rename(json, LoginNameStates.Find("mountChain")!), Is.True);
        Assert.That(json!.ToJsonString(), Is.EqualTo("""{"Accounts":{"MIXED":1,"FreshOne":2}}"""));
        Assert.That(change.Kept, Is.EqualTo(new[] { "mountChain: MIXED" }));
    }

    /// <summary>What is saved for wrong tries of the new name is dropped: nobody had that name.</summary>
    [Test]
    public void WrongTriesOfTheNewNameAreDropped()
    {
        var json = JsonNode.Parse("""{"WrongTries":{"freshone":["a"],"mixed":["b"]}}""");
        Assert.That(new LoginNameChange(Old, New).Rename(json, LoginNameStates.Find("giftCodes")!), Is.True);
        Assert.That(json!.ToJsonString(), Is.EqualTo("""{"WrongTries":{"freshone":["b"]}}"""));
    }

    /// <summary>A ban of a character with the same name stays as it is.</summary>
    [Test]
    public void BanOfACharacterStays()
    {
        var json = JsonNode.Parse("""{"targetKey":"char:mixed","targetDisplay":"mixed"}""");
        Assert.That(new LoginNameChange(Old, New).Rename(json, LoginNameStates.Find("moderation.ban")!), Is.False);
    }

    /// <summary>An offer for one buyer names an account or a character; with a character of that name it still fits.</summary>
    /// <param name="isCharacter">Whether a character has the name.</param>
    [TestCase(true)]
    [TestCase(false)]
    public void OfferForAnAccountOrACharacter(bool isCharacter)
    {
        var json = JsonNode.Parse("""{"Contracts":[{"TargetBuyer":"mixed"}]}""");
        Assert.That(new LoginNameChange(Old, New) { IsNameOfCharacter = isCharacter }.Rename(json, LoginNameStates.Find("escrow")!), Is.EqualTo(!isCharacter));
    }

    /// <summary>Money which came too late belongs to its buyer also after the change, or nobody could send it back.</summary>
    [Test]
    public void BuyersOfLatePaymentsAreRenamed()
    {
        var json = JsonNode.Parse("""{"Contracts":[{"LapsedBuyers":{"PAY1":"mixed","PAY2":"other"},"LatePayments":[{"BuyerLogin":"mixed"},{"BuyerLogin":"other"}]}]}""");
        Assert.That(new LoginNameChange(Old, New).Rename(json, LoginNameStates.Find("escrow")!), Is.True);
        Assert.That(json!.ToJsonString(), Is.EqualTo("""{"Contracts":[{"LapsedBuyers":{"PAY1":"FreshOne","PAY2":"other"},"LatePayments":[{"BuyerLogin":"FreshOne"},{"BuyerLogin":"other"}]}]}"""));
    }

    /// <summary>Active bot-like play flags follow when an account is renamed so its review marks stay attached.</summary>
    [Test]
    public void AntiCheatPlayFlagsFollowAccountRename()
    {
        var entries = new[]
        {
            new HNMO.GameLogic.PlugIns.AntiCheat.AntiCheatPlayFlagEntry { Id = "1", Account = Old, Signal = HNMO.GameLogic.PlugIns.AntiCheat.AntiCheatSignal.RoboticCadence, HitCount = 2 },
            new HNMO.GameLogic.PlugIns.AntiCheat.AntiCheatPlayFlagEntry { Id = "2", Account = "other", Signal = HNMO.GameLogic.PlugIns.AntiCheat.AntiCheatSignal.MultiWindow, HitCount = 1 },
        };
        var json = System.Text.Json.JsonSerializer.SerializeToNode(entries)!;
        var state = LoginNameStates.Find("antiCheatPlayFlags")!;
        Assert.Multiple(() =>
        {
            Assert.That(new LoginNameChange(Old, New).Rename(json, state), Is.True);
            Assert.That(json[0]!["Account"]!.GetValue<string>(), Is.EqualTo(New));
            Assert.That(json[1]!["Account"]!.GetValue<string>(), Is.EqualTo("other"));
            Assert.That(new LoginNameChange(Old, New).Rename(json, state), Is.False);
        });
    }

    /// <summary>Large and small letters alone are no new name.</summary>
    [Test]
    public void SameNameIsRefused() => Assert.That(() => new LoginNameChange("mixed", "MIXED"), Throws.ArgumentException);

    private static IEnumerable<LoginNameState> States() => LoginNameStates.All.Where(s => s.Places.Length > 0);

    /// <summary>Builds the JSON which leads to a place, with another name next to it.</summary>
    private static JsonNode Sample(LoginNamePlace place, string name, string other)
    {
        JsonNode Text(string login) => JsonValue.Create(TextOf(place, login))!;
        var path = place.Path.Split('.');
        JsonNode Build(int i)
        {
            if (i == path.Length)
            {
                return Text(name);
            }

            var isList = path[i].EndsWith("[]", StringComparison.Ordinal);
            var property = isList ? path[i][..^2] : path[i];
            if (property == "{}")
            {
                return new JsonObject { [TextOf(place, other)] = 1, [TextOf(place, name)] = 2 };
            }

            var value = isList ? i == path.Length - 1 ? new JsonArray(Text(other), Text(name)) : new JsonArray(new JsonObject(), Build(i + 1)) : Build(i + 1);
            var json = property.Length == 0 ? value : new JsonObject { [property == "*" ? "any" : property] = value };
            if (i == path.Length - 1 && place.OnlyWhen is { } only)
            {
                json[only.Property] = only.Start + "x";
            }

            return json;
        }

        return Build(0);
    }

    private static string TextOf(LoginNamePlace place, string login)
    {
        if (place.Use == LoginNameUse.Reference)
        {
            return "invited:" + login;
        }

        var written = place.Case switch
        {
            LoginNameCase.Lower => login.ToLowerInvariant(),
            LoginNameCase.Upper => login.ToUpperInvariant(),
            _ => login,
        };
        return place.Format.Replace("*", "x1", StringComparison.Ordinal).Replace("{}", written, StringComparison.Ordinal);
    }
}
