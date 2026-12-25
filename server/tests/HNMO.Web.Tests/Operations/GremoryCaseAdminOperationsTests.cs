// <copyright file="GremoryCaseAdminOperationsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Operations;

using System.Text.Json.Nodes;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.GremoryCase;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Persistence.InMemory;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.Tests.AdminAuth;
using HNMO.Web.Tests.Mcp;
using Moq;

/// <summary>
/// The Gremory Case in the admin panel: a gift into a player's case follows the K3 gift rule (host or delegate, a
/// reason, reviewed, audited, bound by default) and is added once; the list never shows the auth codes.
/// </summary>
[TestFixture]
[NonParallelizable]
public class GremoryCaseAdminOperationsTests
{
    private InMemoryPersistenceContextProvider _provider = null!;
    private GameConfiguration _game = null!;
    private InMemoryAdminAuditRepository _audit = null!;
    private GremoryCaseAdminOperations _operations = null!;
    private AdminActor _actor = null!;
    private Account _ann = null!;

    /// <summary>Makes the shared test admin the host again.</summary>
    [TearDown]
    public void TearDown()
    {
        K3TestHostSetup.UseHost(K3TestHostSetup.HostLogin);
        GremoryCaseStore.CurrentRealm = () => HnmoSeasonInstance.Current;
    }

    /// <summary>An account with a character, a jewel definition and the real confirmation and audit services.</summary>
    /// <returns>The setup task.</returns>
    [SetUp]
    public async Task SetUpAsync()
    {
        GremoryCaseStore.CurrentRealm = () => HnmoSeasonInstance.SeasonNine;
        this._provider = new();
        using (var setup = this._provider.CreateNewContext())
        {
            this._game = setup.CreateNew<GameConfiguration>();
            var jewel = setup.CreateNew<ItemDefinition>();
            jewel.Group = 14;
            jewel.Number = 13;
            jewel.Width = 1;
            jewel.Height = 1;
            jewel.Durability = 1;
            this._game.Items.Add(jewel);
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        using (var context = this._provider.CreateNewPlayerContext(this._game))
        {
            this._ann = context.CreateNew<Account>();
            this._ann.LoginName = "ann";
            var character = context.CreateNew<Character>();
            character.Name = "AnnDK";
            this._ann.Characters.Add(character);
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        var configurations = new Mock<IDataSource<GameConfiguration>>();
        configurations.Setup(source => source.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(this._game);
        this._audit = new();
        this._actor = new("host-id", "Host", "panel", [AdminRoles.Administrator]);
        K3TestHostSetup.UseHost("Host");
        var clock = TimeProvider.System;
        this._operations = new(this._provider, configurations.Object, AdminOperationTestServices.CreateExecutor(audit: this._audit, actor: () => this._actor), new(clock), new() { ReadOnly = false });
    }

    /// <summary>The host previews (nothing written), gives (bound by default, audited), and the list shows it.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task TheHostGivesAnItemIntoTheCaseAsync()
    {
        var draft = Draft();
        var preview = await this._operations.GiveAsync(draft, "Compensation for the outage", false, null, default).ConfigureAwait(false);
        Assert.That(await this.RewardsAsync().ConfigureAwait(false), Is.Empty, "a preview writes nothing");

        var result = await this._operations.GiveAsync(draft, "Compensation for the outage", true, preview["confirmationToken"]!.GetValue<string>(), default).ConfigureAwait(false);
        Assert.That(result["status"]!.GetValue<string>(), Is.EqualTo("Added"));

        var reward = (await this.RewardsAsync().ConfigureAwait(false)).Single();
        Assert.That(reward.Id, Is.EqualTo(draft.RewardId));
        Assert.That(reward.Reward.Storage, Is.EqualTo(GremoryCaseStorage.Character));
        Assert.That(reward.Reward.IsGift, Is.True);
        Assert.That(reward.Reward.Bound, Is.True, "bound by default");
        Assert.That(reward.Reward.GrantedBy, Is.EqualTo("Host"));
        Assert.That(reward.Reward.Reason, Is.EqualTo("Compensation for the outage"));
        Assert.That((await this._audit.ReadAsync(0, 20).ConfigureAwait(false)).Items.Single().Operation, Is.EqualTo("gremory_case_give"));

        var list = await this._operations.ListAsync("ann", default).ConfigureAwait(false);
        var row = (JsonObject)list["rewards"]!.AsArray().Single()!;
        Assert.That(row["character"]!.GetValue<string>(), Is.EqualTo("AnnDK"));
        Assert.That(row["grantedBy"]!.GetValue<string>(), Is.EqualTo("Host"));
        Assert.That(list.ToJsonString(), Does.Not.Contain("auth").And.Not.Contain(reward.Reward.AuthCode.ToString(System.Globalization.CultureInfo.InvariantCulture)));
    }

    /// <summary>The same reviewed gift given twice (a retry) adds one reward.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task TheSameGiftTwiceAddsOneRewardAsync()
    {
        var draft = Draft() with { CharacterName = null };
        await this.GiveAsync(draft).ConfigureAwait(false);
        await this.GiveAsync(draft).ConfigureAwait(false);
        var rewards = await this.RewardsAsync().ConfigureAwait(false);
        Assert.That(rewards, Has.Count.EqualTo(1));
        Assert.That(rewards[0].Reward.Storage, Is.EqualTo(GremoryCaseStorage.Account));
    }

    /// <summary>An admin who is neither the host nor a delegate can't give; nothing is written.</summary>
    [Test]
    public void AnotherAdminCantGive()
    {
        this._actor = new("other-id", "Other", "panel", [AdminRoles.Administrator]);
        Assert.ThrowsAsync<AdminOperationException>(async () => await this.GiveAsync(Draft()).ConfigureAwait(false));
        Assert.That(this.RewardsAsync().AsTask().Result, Is.Empty);
    }

    /// <summary>A delegate can't choose unbound; the host's default applies.</summary>
    [Test]
    public void ADelegateCantChooseUnbound()
    {
        AdminGiftAuthorityService.SaveHostSettings(new HostSettings
        {
            HostLoginName = "Host",
            HostAdminUserId = "host-id",
            GiftBoundByDefault = true,
            GiftDelegates = [new GiftDelegateRule { LoginName = "gm1", DailyItemLimit = 5, GrantedBy = "Host", GrantedAtUtc = DateTimeOffset.UtcNow }],
        });
        this._actor = new("gm1", "gm1", "panel", [AdminRoles.Administrator]);
        Assert.ThrowsAsync<AdminOperationException>(async () => await this.GiveAsync(Draft() with { Bound = false }).ConfigureAwait(false));
        Assert.That(this.RewardsAsync().AsTask().Result, Is.Empty);
    }

    /// <summary>An unknown item, an unknown character, no reason, and a viewer listing are refused.</summary>
    [Test]
    public void BadInputIsRefused()
    {
        Assert.ThrowsAsync<AdminOperationException>(async () => await this.GiveAsync(Draft() with { Group = 0, Number = 1 }).ConfigureAwait(false), "unknown item");
        Assert.ThrowsAsync<AdminOperationException>(async () => await this.GiveAsync(Draft() with { Luck = true }).ConfigureAwait(false), "an option the item can't have");
        Assert.ThrowsAsync<AdminOperationException>(async () => await this.GiveAsync(Draft() with { CharacterName = "Nobody" }).ConfigureAwait(false), "unknown character");
        Assert.ThrowsAsync<AdminOperationException>(async () => await this._operations.GiveAsync(Draft(), " ", false, null, default).ConfigureAwait(false), "no reason");
        Assert.That(this.RewardsAsync().AsTask().Result, Is.Empty);

        this._actor = this._actor with { Roles = [AdminRoles.Viewer] };
        Assert.ThrowsAsync<AdminOperationException>(async () => await this._operations.ListAsync("ann", default).ConfigureAwait(false), "a viewer can't list");
    }

    /// <summary>The same reward id with another item is a conflict, never a false "Added"; nothing more is written.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task TheSameIdWithAnotherItemIsAConflictAsync()
    {
        using (var setup = this._provider.CreateNewContext())
        {
            var soul = setup.CreateNew<ItemDefinition>();
            soul.Group = 14;
            soul.Number = 14;
            soul.Width = 1;
            soul.Height = 1;
            soul.Durability = 1;
            this._game.Items.Add(soul);
        }

        var draft = Draft();
        await this.GiveAsync(draft).ConfigureAwait(false);
        var error = Assert.ThrowsAsync<AdminOperationException>(async () => await this.GiveAsync(draft with { Number = 14 }).ConfigureAwait(false));
        Assert.That(error!.Kind, Is.EqualTo(AdminOperationErrorKind.Conflict));
        var error2 = Assert.ThrowsAsync<AdminOperationException>(async () => await this.GiveAsync(draft with { CharacterName = null }).ConfigureAwait(false));
        Assert.That(error2!.Kind, Is.EqualTo(AdminOperationErrorKind.Conflict), "another storage");
        var reward = (await this.RewardsAsync().ConfigureAwait(false)).Single();
        Assert.That(reward.Reward.Item.Number, Is.EqualTo(13));
    }

    /// <summary>A delegate's daily limit counts a gift only once its confirmation was taken: a bad token costs nothing.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task ABadConfirmationDoesNotCountTowardsTheLimitAsync()
    {
        AdminGiftAuthorityService.SaveHostSettings(new HostSettings
        {
            HostLoginName = "Host",
            HostAdminUserId = "host-id",
            GiftBoundByDefault = true,
            GiftDelegates = [new GiftDelegateRule { LoginName = "gm1", DailyItemLimit = 1, GrantedBy = "Host", GrantedAtUtc = DateTimeOffset.UtcNow }],
        });
        this._actor = new("gm1", "gm1", "panel", [AdminRoles.Administrator]);
        var draft = Draft();
        await this._operations.GiveAsync(draft, "Compensation for the outage", false, null, default).ConfigureAwait(false);
        Assert.ThrowsAsync<AdminOperationException>(async () => await this._operations.GiveAsync(draft, "Compensation for the outage", true, "not-the-token", default).ConfigureAwait(false));

        await this.GiveAsync(draft).ConfigureAwait(false);
        Assert.That(await this.RewardsAsync().ConfigureAwait(false), Has.Count.EqualTo(1), "the one gift of the day still went");
    }

    /// <summary>The review of a gift into a full case names the oldest reward it will remove.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task TheReviewShowsTheEvictionAsync()
    {
        var now = new DateTime(2026, 12, 12, 1, 0, 0, DateTimeKind.Utc);
        GremoryCaseStore.UtcNow = () => now;
        try
        {
            var characterId = this._ann.Characters.Single().GetId();
            var first = Guid.Empty;
            for (var i = 0; i < GremoryCaseStore.MaximumPerView; i++)
            {
                var added = await GremoryCaseStore.AddAsync(this._provider, this._game, this._ann.GetId(), GremoryCaseStorage.Character, characterId, "AnnDK", new GremoryCaseItem { Group = 14, Number = 13, Durability = 1 }, GremoryCaseSource.BloodCastle, 7, null, "game", Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance).ConfigureAwait(false);
                first = first == Guid.Empty ? added.Id : first;
                now = now.AddSeconds(1);
            }

            var preview = await this._operations.GiveAsync(Draft(), "Compensation for the outage", false, null, default).ConfigureAwait(false);
            var removes = preview.ToJsonString();
            Assert.That(removes, Does.Contain("removesOldest").And.Contain(first.ToString("N")));
        }
        finally
        {
            GremoryCaseStore.UtcNow = () => DateTime.UtcNow;
        }
    }

    /// <summary>The host and a delegate set the event reward expiry (audited); another admin and 0 days are refused.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task TheHostOrADelegateSetsTheEventRewardDaysAsync()
    {
        Assert.That((await this._operations.GetSettingsAsync(default).ConfigureAwait(false))["eventRewardDays"]!.GetValue<int>(), Is.EqualTo(7), "the default");
        var saved = await this._operations.SaveEventRewardDaysAsync(30, default).ConfigureAwait(false);
        Assert.That(saved["before"]!.GetValue<int>(), Is.EqualTo(7));
        Assert.That(AdminGiftAuthorityService.LoadHostSettings().GremoryEventRewardDays, Is.EqualTo(30));
        Assert.That((await this._audit.ReadAsync(0, 20).ConfigureAwait(false)).Items.Single().Operation, Is.EqualTo("gremory_case_settings_save"));
        Assert.ThrowsAsync<AdminOperationException>(async () => await this._operations.SaveEventRewardDaysAsync(0, default).ConfigureAwait(false), "0 days");

        var settings = AdminGiftAuthorityService.LoadHostSettings();
        settings.GiftDelegates = [new GiftDelegateRule { LoginName = "gm1", DailyItemLimit = 5, GrantedBy = "Host", GrantedAtUtc = DateTimeOffset.UtcNow }];
        AdminGiftAuthorityService.SaveHostSettings(settings);
        this._actor = new("gm1", "gm1", "panel", [AdminRoles.Administrator]);
        await this._operations.SaveEventRewardDaysAsync(14, default).ConfigureAwait(false);
        Assert.That(AdminGiftAuthorityService.LoadHostSettings().GremoryEventRewardDays, Is.EqualTo(14), "a delegate may");

        this._actor = new("other-id", "Other", "panel", [AdminRoles.Administrator]);
        Assert.ThrowsAsync<AdminOperationException>(async () => await this._operations.SaveEventRewardDaysAsync(3, default).ConfigureAwait(false), "another admin");
        Assert.That(AdminGiftAuthorityService.LoadHostSettings().GremoryEventRewardDays, Is.EqualTo(14));
    }

    /// <summary>After an unknown outcome only the unchanged gift keeps its reward id; any change gets a new one.</summary>
    [Test]
    public void AChangedGiftAfterAnUnknownOutcomeGetsANewId()
    {
        var draft = Draft();
        var id = draft.RewardId;
        Assert.That(HNMO.Web.AdminPanel.Pages.GremoryCase.RewardIdFor(id, draft, "r", null), Is.EqualTo(id), "nothing uncertain");
        Assert.That(HNMO.Web.AdminPanel.Pages.GremoryCase.RewardIdFor(id, draft, "r", (draft, "r")), Is.EqualTo(id), "the same gift again");
        Assert.That(HNMO.Web.AdminPanel.Pages.GremoryCase.RewardIdFor(id, draft with { Number = 14 }, "r", (draft, "r")), Is.Not.EqualTo(id), "another item");
        Assert.That(HNMO.Web.AdminPanel.Pages.GremoryCase.RewardIdFor(id, draft with { Bound = false }, "r", (draft, "r")), Is.Not.EqualTo(id), "another bound choice");
        Assert.That(HNMO.Web.AdminPanel.Pages.GremoryCase.RewardIdFor(id, draft with { CharacterName = null }, "r", (draft, "r")), Is.Not.EqualTo(id), "another storage");
        Assert.That(HNMO.Web.AdminPanel.Pages.GremoryCase.RewardIdFor(id, draft, "other", (draft, "r")), Is.Not.EqualTo(id), "another reason");
    }

    /// <summary>The page: a database error shows a message instead of breaking it.</summary>
    [Test]
    public void ThePageShowsADatabaseError()
    {
        var configurations = new Mock<IDataSource<GameConfiguration>>();
        configurations.Setup(source => source.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("The database is down."));
        var broken = new GremoryCaseAdminOperations(this._provider, configurations.Object, AdminOperationTestServices.CreateExecutor(audit: this._audit, actor: () => this._actor), new(TimeProvider.System), new() { ReadOnly = false });
        using var context = this.PageContext(broken);
        var page = context.Render<HNMO.Web.AdminPanel.Pages.GremoryCase>();
        page.Find("#gc-login").Change("ann");
        page.Find("#gc-load").Click();
        Assert.That(page.Find("#gremory-status").TextContent, Does.Contain("database couldn't be reached"));
    }

    /// <summary>The page: while a gift is under review, the account can't change (the review is of that account).</summary>
    [Test]
    public void TheAccountIsLockedWhileReviewing()
    {
        using var context = this.PageContext(this._operations);
        var page = context.Render<HNMO.Web.AdminPanel.Pages.GremoryCase>();
        page.Find("#gc-login").Change("ann");
        page.Find("#gc-character").Input("AnnDK");
        page.Find("#gc-reason").Change("Compensation for the outage");
        Assert.That(page.Find("#gc-login").HasAttribute("disabled"), Is.False);
        page.Find("#gc-review").Click();
        page.WaitForAssertion(() => Assert.That(page.Find("#gc-review-box").TextContent, Does.Contain("ann")));
        Assert.That(page.Find("#gc-login").HasAttribute("disabled"), Is.True);
    }

    private static GremoryCaseGiftDraft Draft() => new(Guid.NewGuid(), "ann", "AnnDK", 14, 13, 0, false, false, 0, 0, 7, null);

    private BunitContext PageContext(GremoryCaseAdminOperations operations)
    {
        var context = new BunitContext();
        context.AddAdministratorAuthorization();
        context.Services.AddSingleton(operations);
        context.Services.AddSingleton(Mock.Of<IDataSource<GameConfiguration>>(source => source.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()) == ValueTask.FromResult(this._game)));
        context.Services.AddSingleton<HNMO.Web.Shared.Services.NavigationHistory>();
        return context;
    }

    private async Task GiveAsync(GremoryCaseGiftDraft draft)
    {
        var preview = await this._operations.GiveAsync(draft, "Compensation for the outage", false, null, default).ConfigureAwait(false);
        await this._operations.GiveAsync(draft, "Compensation for the outage", true, preview["confirmationToken"]!.GetValue<string>(), default).ConfigureAwait(false);
    }

    private ValueTask<IReadOnlyList<GremoryCaseEntry>> RewardsAsync() => GremoryCaseStore.ListAccountAsync(this._provider, this._game, this._ann.GetId());
}
