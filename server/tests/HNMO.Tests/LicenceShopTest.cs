// <copyright file="LicenceShopTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;

/// <summary>
/// The licence shop of the server (owner, 2026-11-28): the hub's packages kept 6 hours, purchases tied to a request made
/// silently, the backoff that keeps hub calls few (about 8 a purchase), bank transfers, and the automatic error key.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class LicenceShopTest
{
    private const string Hub = "http://127.0.0.1:57843";
    private string? _oldHub;
    private string? _oldKey;
    private string _oldMachine = string.Empty;
    private string _oldFolder = string.Empty;
    private string _oldLegacyFolder = string.Empty;
    private string? _oldState;
    private DirectoryInfo _dir = null!;

    /// <summary>A stub hub and a state file of its own.</summary>
    [SetUp]
    public void SetUp()
    {
        this._oldHub = Environment.GetEnvironmentVariable("HNMO_DEVELOPER_HUB");
        this._oldKey = Environment.GetEnvironmentVariable("HNMO_AUTO_ERROR_FORWARD_KEY");
        this._oldMachine = DeveloperHub.MachineId;
        this._oldFolder = DeveloperHub.FolderCode;
        this._oldLegacyFolder = DeveloperHub.LegacyFolderCode;
        this._oldState = DeveloperHub.StateFile;
        this._dir = Directory.CreateTempSubdirectory();
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", Hub);
        Environment.SetEnvironmentVariable("HNMO_AUTO_ERROR_FORWARD_KEY", null);
        DeveloperHub.MachineId = "1234567890abcdef";
        DeveloperHub.FolderCode = string.Empty;
        DeveloperHub.LegacyFolderCode = string.Empty;
        DeveloperHub.StateFile = Path.Combine(this._dir.FullName, "developer-hub.json");
        DeveloperHub.ResetMemoryState();
        DeveloperHub.ResetShopCache();
    }

    /// <summary>Gives the test run its settings back.</summary>
    [TearDown]
    public void TearDown()
    {
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", this._oldHub);
        Environment.SetEnvironmentVariable("HNMO_AUTO_ERROR_FORWARD_KEY", this._oldKey);
        DeveloperHub.MachineId = this._oldMachine;
        DeveloperHub.FolderCode = this._oldFolder;
        DeveloperHub.LegacyFolderCode = this._oldLegacyFolder;
        DeveloperHub.StateFile = this._oldState;
        DeveloperHub.ResetMemoryState();
        DeveloperHub.ResetShopCache();
        this._dir.Delete(recursive: true);
    }

    /// <summary>The packages are read once and kept 6 hours; a forced refresh asks again at most every 5 minutes.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PackagesAreKeptSixHoursAsync()
    {
        using var hub = new StubHub();
        using var client = new HttpClient(hub);
        var now = new DateTime(2026, 11, 28, 1, 0, 0, DateTimeKind.Utc);
        var first = await DeveloperHub.GetPackagesAsync(nowUtc: now, client: client).ConfigureAwait(false);
        Assert.That(first.Ok, Is.True);
        Assert.That(first.Packages.Select(p => p.Id), Is.EqualTo(new[] { "trial-14", "standard-year", "players-100", "folders-2", "folders-bad" }));
        Assert.That((first.Stripe, first.PayOs, first.Bank), Is.EqualTo((true, false, true)));
        var standard = first.Packages[1];
        Assert.That(standard.NameVi, Is.EqualTo("Tiêu chuẩn"));
        Assert.That(standard.Prices["vnd"], Is.EqualTo(4_990_000));
        Assert.That(standard.Seasons, Is.EqualTo(new[] { "s6", "s9", "classic" }));
        Assert.That(first.Packages[2].Addon, Is.EqualTo("players"));

        await DeveloperHub.GetPackagesAsync(nowUtc: now.AddHours(5), client: client).ConfigureAwait(false);
        Assert.That(hub.Count("/api/licence-packages"), Is.EqualTo(1), "fresh for 6 hours");
        await DeveloperHub.GetPackagesAsync(force: true, nowUtc: now.AddHours(5), client: client).ConfigureAwait(false);
        await DeveloperHub.GetPackagesAsync(force: true, nowUtc: now.AddHours(5).AddMinutes(1), client: client).ConfigureAwait(false);
        Assert.That(hub.Count("/api/licence-packages"), Is.EqualTo(2), "one forced refresh in 5 minutes");

        DeveloperHub.ResetShopCache();
        hub.Fail = true;
        var restored = await DeveloperHub.GetPackagesAsync(nowUtc: now.AddHours(5).AddMinutes(2), client: client).ConfigureAwait(false);
        Assert.That(restored.Packages, Has.Count.EqualTo(5), "a restart reads the list kept in the state file");
        Assert.That(hub.Count("/api/licence-packages"), Is.EqualTo(2));
    }

    /// <summary>
    /// A card purchase makes the licence request silently, then asks on the backoff (20 s, 40 s, 1, 2, 4, 8, 15 min) and
    /// stops; the hub's retryAfterSeconds is a minimum; a licence with a new id ends the wait.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CardPurchaseAsksOnTheBackoffAsync()
    {
        using var hub = new StubHub();
        using var client = new HttpClient(hub);
        var checkout = await DeveloperHub.StartCheckoutAsync("standard-year", "aud", "stripe", string.Empty, string.Empty, client: client).ConfigureAwait(false);
        Assert.That(checkout.Url, Is.EqualTo("https://checkout.example/pay/1"));
        Assert.That(hub.Count("/api/request"), Is.EqualTo(1), "a request is made silently");
        Assert.That(hub.Last("/api/request")!["name"]!.GetValue<string>(), Is.EqualTo("HNMO host"));
        var sent = hub.Last("/api/licence-checkout")!;
        Assert.That((sent["packageId"]!.GetValue<string>(), sent["currency"]!.GetValue<string>(), sent["provider"]!.GetValue<string>()), Is.EqualTo(("standard-year", "aud", "stripe")));
        Assert.That(sent["token"]!.GetValue<string>(), Is.EqualTo(DeveloperHub.ReadState().Request!.Token));

        var start = DeveloperHub.ReadState().Purchase!.StartedUtc;
        Assert.That(await DeveloperHub.PollPurchaseAsync(start.AddSeconds(10), client).ConfigureAwait(false), Is.Null);
        Assert.That(hub.Count("/api/licence"), Is.Zero, "not before the first step");

        var at = start;
        foreach (var step in DeveloperHub.PurchaseBackoff)
        {
            at += step;
            await DeveloperHub.PollPurchaseAsync(at, client).ConfigureAwait(false);
            await DeveloperHub.PollPurchaseAsync(at.AddSeconds(5), client).ConfigureAwait(false);
        }

        Assert.That(hub.Count("/api/licence"), Is.EqualTo(DeveloperHub.PurchaseBackoff.Count), "one ask per step, about 8 a purchase");
        Assert.That(DeveloperHub.ReadState().Purchase, Is.Null, "then it stops");

        // The hub's retryAfterSeconds is a minimum.
        DeveloperHub.ResetMemoryState();
        File.Delete(DeveloperHub.StateFile!);
        hub.RetryAfter = 600;
        await DeveloperHub.StartCheckoutAsync("standard-year", "aud", "stripe", "Minh", "minh@example.test", client: client).ConfigureAwait(false);
        var purchase = DeveloperHub.ReadState().Purchase!;
        await DeveloperHub.PollPurchaseAsync(purchase.NextCheckUtc, client).ConfigureAwait(false);
        Assert.That(DeveloperHub.ReadState().Purchase!.NextCheckUtc - purchase.NextCheckUtc, Is.EqualTo(TimeSpan.FromSeconds(600)));

        hub.Licence = "{\"payload\":\"" + Convert.ToBase64String("{\"id\":\"L-new\"}"u8.ToArray()) + "\",\"signature\":\"\"}";
        var due = DeveloperHub.ReadState().Purchase!.NextCheckUtc;
        Assert.That(await DeveloperHub.PollPurchaseAsync(due, client).ConfigureAwait(false), Is.EqualTo(hub.Licence));
        Assert.That(DeveloperHub.ReadState().Purchase, Is.Not.Null, "the waiting ends only once the licence is installed");
        DeveloperHub.CompletePurchase();
        Assert.That(DeveloperHub.ReadState().Purchase, Is.Null);
    }

    /// <summary>The folders package carries its folder count; a count that is not positive reads as none.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FoldersPackageCarriesItsCountAsync()
    {
        using var hub = new StubHub();
        using var client = new HttpClient(hub);
        var catalogue = await DeveloperHub.GetPackagesAsync(client: client).ConfigureAwait(false);
        Assert.That(catalogue.Packages.Single(p => p.Id == "folders-2").AddFolders, Is.EqualTo(2));
        Assert.That(catalogue.Packages.Single(p => p.Id == "folders-bad").AddFolders, Is.Zero);
        Assert.That(catalogue.Packages.Single(p => p.Id == "players-100").AddFolders, Is.Zero);
    }

    /// <summary>The hub's folder-capacity refusal is read in English and Vietnamese and starts no purchase.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FolderCapacityRefusalIsExplainedAndStartsNothingAsync()
    {
        using var hub = new StubHub { CheckoutRefusal = """{"error":"folder-capacity","current":48,"requested":5,"remaining":2,"max":50}""" };
        using var client = new HttpClient(hub);
        var checkout = await DeveloperHub.StartCheckoutAsync("folders-5", "aud", "stripe", string.Empty, string.Empty, client: client).ConfigureAwait(false);
        Assert.That(checkout.Started, Is.False);
        Assert.That(checkout.Code, Is.EqualTo("folder-capacity"));
        Assert.That(checkout.Remaining, Is.EqualTo(2));
        Assert.That(checkout.En, Does.Contain("add 2 more").And.Contain("Nothing was charged"));
        Assert.That(checkout.Vi, Does.Contain("thêm được 2 folder").And.Contain("Chưa bị trừ tiền"));
        Assert.That(DeveloperHub.ReadState().Purchase, Is.Null, "nothing to wait for");

        hub.CheckoutRefusal = """{"error":"addon-provider"}""";
        var payos = await DeveloperHub.StartCheckoutAsync("folders-2", "vnd", "payos", string.Empty, string.Empty, client: client).ConfigureAwait(false);
        Assert.That((payos.Started, payos.Code), Is.EqualTo((false, "addon-provider")));

        hub.CheckoutRefusal = """{"error":"lifetime-plan"}""";
        var month = await DeveloperHub.StartCheckoutAsync("starter-month", "aud", "stripe", string.Empty, string.Empty, client: client).ConfigureAwait(false);
        Assert.That((month.Started, month.Code), Is.EqualTo((false, "lifetime-plan")));
        Assert.That(month.Vi, Does.Contain("không có ngày hết hạn"), "not just the number of the answer");
    }

    private static string LicenceFileOf(string id, int? revision)
    {
        var body = revision is { } r ? $"{{\"id\":\"{id}\",\"revision\":{r}}}" : $"{{\"id\":\"{id}\"}}";
        return "{\"payload\":\"" + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(body)) + "\",\"signature\":\"\"}";
    }

    /// <summary>
    /// An add-on's licence has the same id and a newer revision: it is handed over only for this purchase's order, the waiting ends
    /// only when the caller says it is installed, and old, repeated or wrong-order answers are never offered.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SameIdNewerRevisionIsInstalledOnlyForThisOrderAsync()
    {
        using var hub = new StubHub();
        using var client = new HttpClient(hub);
        DeveloperHub.LicenceFile = LicenceFileOf("L-host", 3);
        try
        {
            await DeveloperHub.StartCheckoutAsync("folders-2", "aud", "stripe", string.Empty, string.Empty, client: client).ConfigureAwait(false);
            var purchase = DeveloperHub.ReadState().Purchase!;
            Assert.That((purchase.PreviousLicenceId, purchase.PreviousRevision, purchase.Order), Is.EqualTo(("L-host", 3, "O9")));
            var at = purchase.NextCheckUtc;

            // The same licence as in use, an older one, one without a revision and another order's licence are all refused.
            foreach (var (licence, order) in new[] { (LicenceFileOf("L-host", 3), "O9"), (LicenceFileOf("L-host", 2), "O9"), (LicenceFileOf("L-host", 9), "OTHER"), (LicenceFileOf("L-host", null), "O9") })
            {
                hub.Licence = licence;
                hub.AnswerOrder = (order, "issued");
                at = at.AddMinutes(1);
                Assert.That(await DeveloperHub.CheckPurchaseNowAsync(at, client).ConfigureAwait(false), Is.Null, order);
                Assert.That(DeveloperHub.ReadState().Purchase, Is.Not.Null, "still waiting");
            }

            // The right order, the same id, a newer revision.
            var good = LicenceFileOf("L-host", 4);
            hub.Licence = good;
            hub.AnswerOrder = ("O9", "issued");
            Assert.That(await DeveloperHub.CheckPurchaseNowAsync(at.AddMinutes(1), client).ConfigureAwait(false), Is.EqualTo(good));
            Assert.That(DeveloperHub.ReadState().Purchase, Is.Not.Null, "the waiting ends only after the install");
            Assert.That(DeveloperHub.MayReplace(DeveloperHub.LicenceFile, good), Is.True);
            DeveloperHub.CompletePurchase();
            Assert.That(DeveloperHub.ReadState().Purchase, Is.Null);

            // The installer's guard: the same id only with a higher revision; another id is allowed.
            Assert.That(DeveloperHub.MayReplace(good, LicenceFileOf("L-host", 4)), Is.False);
            Assert.That(DeveloperHub.MayReplace(good, LicenceFileOf("L-host", 3)), Is.False);
            Assert.That(DeveloperHub.MayReplace(good, LicenceFileOf("L-other", 1)), Is.True);
            Assert.That(DeveloperHub.LicenceRevisionOf(good), Is.EqualTo(4));
        }
        finally
        {
            DeveloperHub.LicenceFile = null;
        }
    }

    /// <summary>
    /// A linked server gets the licence it was given without a request: with the account's token, a new or changed one only,
    /// not while a purchase waits, and seldom after a refusal.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task GivenLicenceArrivesWithoutARequestAsync()
    {
        using var hub = new StubHub();
        using var client = new HttpClient(hub);
        var now = new DateTime(2026, 12, 24, 1, 0, 0, DateTimeKind.Utc);
        Assert.That(DeveloperHub.IsGivenLicenceCheckDue(now, isLinked: true), Is.False, "no token");
        Assert.That((await DeveloperHub.FetchGivenLicenceAsync(now, client).ConfigureAwait(false)).Outcome, Is.EqualTo(GivenLicenceOutcome.SignInEnded));
        Assert.That(hub.Count("/api/account/host-licence"), Is.Zero);

        DeveloperHub.ChangeState(s => s.HostAccountToken = "account-token");
        DeveloperHub.LicenceFile = LicenceFileOf("L-host", 3);
        var oldFolder = DeveloperHub.FolderCode;
        DeveloperHub.FolderCode = "00aa11bb22cc33dd";
        try
        {
            Assert.That(DeveloperHub.IsGivenLicenceCheckDue(now, isLinked: false), Is.False, "not linked");
            Assert.That(DeveloperHub.IsGivenLicenceCheckDue(now, isLinked: true), Is.True);

            var changed = LicenceFileOf("L-host", 4);
            hub.Given = changed;
            hub.RetryAfter = 3300;
            Assert.That(await DeveloperHub.FetchGivenLicenceAsync(now, client).ConfigureAwait(false), Is.EqualTo(new GivenLicenceAnswer(GivenLicenceOutcome.Given, changed)));
            var ask = hub.Last("/api/account/host-licence")!;
            Assert.That((ask["machine"]!.GetValue<string>(), ask["haveId"]!.GetValue<string>(), ask["haveRevision"]!.GetValue<int>()), Is.EqualTo(("1234567890abcdef", "L-host", 3)));
            Assert.That(hub.Authorization, Is.EqualTo("Bearer account-token"));
            Assert.That(ask["folder"]!.GetValue<string>(), Is.EqualTo("00aa11bb22cc33dd"), "each folder has its own sign-in");
            Assert.That(hub.Count("/api/request"), Is.Zero, "no request was made");
            Assert.That(DeveloperHub.IsGivenLicenceCheckDue(now.AddMinutes(54), isLinked: true), Is.False);
            Assert.That(DeveloperHub.IsGivenLicenceCheckDue(now.AddMinutes(55), isLinked: true), Is.True);

            // The same, an older and a broken licence are never offered.
            foreach (var licence in new[] { LicenceFileOf("L-host", 3), LicenceFileOf("L-host", 2), "nonsense" })
            {
                hub.Given = licence;
                Assert.That(await DeveloperHub.FetchGivenLicenceAsync(now, client).ConfigureAwait(false), Is.EqualTo(new GivenLicenceAnswer(GivenLicenceOutcome.NothingNew)), licence);
            }

            hub.RetryAfter = null;
            hub.Given = null;
            Assert.That((await DeveloperHub.FetchGivenLicenceAsync(now, client).ConfigureAwait(false)).Outcome, Is.EqualTo(GivenLicenceOutcome.SignInEnded));
            Assert.That(DeveloperHub.IsAccountSignInNeeded(DeveloperHub.ReadState()), Is.True);
            Assert.That(DeveloperHub.IsGivenLicenceCheckDue(now.AddHours(23), isLinked: true), Is.False, "refused: once a day");
            Assert.That(DeveloperHub.IsGivenLicenceCheckDue(now.AddHours(24), isLinked: true), Is.True);

            DeveloperHub.ChangeState(s => s.Purchase = new DeveloperHubPurchase());
            Assert.That(DeveloperHub.IsGivenLicenceCheckDue(now.AddHours(25), isLinked: true), Is.True, "a plan may be given while a purchase waits");
        }
        finally
        {
            DeveloperHub.FolderCode = oldFolder;
            DeveloperHub.LicenceFile = null;
        }
    }

    /// <summary>
    /// Each question runs a function of the hub, so a server that nothing changes for asks once a day. It looks at the hub's
    /// mark every half hour (no function runs), and when somebody opens the admin panel; only a moved mark makes it ask.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OnlyAChangeOnTheHubMakesAServerAskAsync()
    {
        using var hub = new StubHub { Given = LicenceFileOf("L-host", 1), Mark = """{"all":5,"machines":{}}""" };
        using var client = new HttpClient(hub);
        var now = new DateTime(2026, 12, 26, 1, 0, 0, DateTimeKind.Utc);
        DeveloperHub.ResetGivenLicenceSoon();
        DeveloperHub.ChangeState(s => s.HostAccountToken = "account-token");

        async Task RoundsAsync(DateTime from, DateTime to)
        {
            for (var at = from; at < to; at = at.AddSeconds(20))
            {
                if (DeveloperHub.IsHostMarkCheckDue(at))
                {
                    await DeveloperHub.CheckHostMarkAsync(at, client).ConfigureAwait(false);
                }

                if (DeveloperHub.IsGivenLicenceCheckDue(at, isLinked: true))
                {
                    await DeveloperHub.FetchGivenLicenceAsync(at, client).ConfigureAwait(false);
                }
            }
        }

        await RoundsAsync(now, now.AddDays(1)).ConfigureAwait(false);
        Assert.That((hub.Count("/api/account/host-licence"), hub.Count("/api/host-mark")), Is.EqualTo((1, 48)), "one question a day");

        // A change for another computer: nothing. One for this computer or for all: one question each.
        now = now.AddDays(1).AddMinutes(-1);
        DeveloperHub.ChangeState(s => s.GivenLicenceNextUtc = now.AddDays(1));
        hub.Mark = """{"all":5,"machines":{"0011223344556677":9}}""";
        await RoundsAsync(now, now.AddHours(1)).ConfigureAwait(false);
        Assert.That(hub.Count("/api/account/host-licence"), Is.EqualTo(1));
        hub.Mark = $$$"""{"all":5,"machines":{"{{{DeveloperHub.MachineMark("1234567890abcdef")}}}":10}}""";
        await RoundsAsync(now.AddHours(1), now.AddHours(2)).ConfigureAwait(false);
        Assert.That(hub.Count("/api/account/host-licence"), Is.EqualTo(2));
        hub.Mark = """{"all":11,"machines":{}}""";
        await RoundsAsync(now.AddHours(2), now.AddHours(3)).ConfigureAwait(false);
        Assert.That(hub.Count("/api/account/host-licence"), Is.EqualTo(3));

        // Opening the admin panel lets it look at once, at most once a minute.
        var opened = now.AddHours(3);
        DeveloperHub.ChangeState(s => s.HostMarkNextUtc = opened.AddMinutes(20));
        Assert.That(DeveloperHub.AskForGivenLicenceSoon(opened), Is.True);
        Assert.That(DeveloperHub.IsHostMarkCheckDue(opened), Is.True);
        Assert.That(await DeveloperHub.CheckHostMarkAsync(opened, client).ConfigureAwait(false), Is.False);
        Assert.That(DeveloperHub.AskForGivenLicenceSoon(opened.AddSeconds(30)), Is.False, "once a minute");
        Assert.That(DeveloperHub.AskForGivenLicenceSoon(opened.AddSeconds(61)), Is.True);

        // An older hub without the mark is looked at once a day, one that doesn't answer once an hour.
        hub.Mark = null;
        await DeveloperHub.CheckHostMarkAsync(opened, client).ConfigureAwait(false);
        Assert.That(DeveloperHub.IsHostMarkCheckDue(opened.AddHours(23)), Is.False);
        hub.ThrowNetworkError = true;
        Assert.That(await DeveloperHub.CheckHostMarkAsync(opened, client).ConfigureAwait(false), Is.False);
        Assert.That((DeveloperHub.IsHostMarkCheckDue(opened.AddMinutes(59)), DeveloperHub.IsHostMarkCheckDue(opened.AddHours(1))), Is.EqualTo((false, true)));
    }

    /// <summary>
    /// The hub sends a new sign-in before the old one ends; the server keeps it and uses it from then on. An answer about an old
    /// sign-in never replaces the one the host made meanwhile, and a hub that can't answer ends nothing.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AccountSignInIsRenewedAsync()
    {
        using var hub = new StubHub { Given = LicenceFileOf("L-host", 4), NewToken = "second-token" };
        using var client = new HttpClient(hub);
        var now = new DateTime(2026, 12, 24, 1, 0, 0, DateTimeKind.Utc);
        DeveloperHub.ChangeState(s => (s.HostAccountToken, s.HostAccountRefusedUtc) = ("account-token", now.AddDays(-1)));
        await DeveloperHub.FetchGivenLicenceAsync(now, client).ConfigureAwait(false);
        Assert.That(DeveloperHub.ReadState().HostAccountToken, Is.EqualTo("second-token"));
        Assert.That(DeveloperHub.IsAccountSignInNeeded(DeveloperHub.ReadState()), Is.False, "the hub took it, so an earlier refusal is over");

        hub.NewToken = null;
        await DeveloperHub.FetchGivenLicenceAsync(now, client).ConfigureAwait(false);
        Assert.That(hub.Authorization, Is.EqualTo("Bearer second-token"));
        Assert.That(DeveloperHub.ReadState().HostAccountToken, Is.EqualTo("second-token"));

        foreach (var given in new[] { hub.Given, null })
        {
            hub.Given = given;
            hub.NewToken = "late-token";
            hub.OnGiven = () => DeveloperHub.ChangeState(s => s.HostAccountToken = "host-signed-in-again");
            await DeveloperHub.FetchGivenLicenceAsync(now, client).ConfigureAwait(false);
            Assert.That(DeveloperHub.ReadState().HostAccountToken, Is.EqualTo("host-signed-in-again"));
            Assert.That(DeveloperHub.ReadState().HostAccountRefusedUtc, Is.Null);
            DeveloperHub.ChangeState(s => s.HostAccountToken = "second-token");
        }

        hub.OnGiven = () => throw new HttpRequestException("no network");
        Assert.That((await DeveloperHub.FetchGivenLicenceAsync(now, client).ConfigureAwait(false)).Outcome, Is.EqualTo(GivenLicenceOutcome.NotAnswered));
        Assert.That(DeveloperHub.IsAccountSignInNeeded(DeveloperHub.ReadState()), Is.False);
    }

    /// <summary>
    /// A bank transfer can wait for days: a plan the developer gives meanwhile is brought at once, the sign-in is renewed, and the
    /// purchase goes on waiting for the licence of its own order, also when that has the same id.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AGivenPlanArrivesWhileAPurchaseWaitsAsync()
    {
        using var hub = new StubHub { Given = LicenceFileOf("L-host", 4), NewToken = "second-token" };
        using var client = new HttpClient(hub);
        var now = new DateTime(2026, 12, 24, 1, 0, 0, DateTimeKind.Utc);
        DeveloperHub.ChangeState(s => s.HostAccountToken = "account-token");
        DeveloperHub.LicenceFile = LicenceFileOf("L-host", 3);
        try
        {
            DeveloperHub.ChangeState(s => s.Purchase = new DeveloperHubPurchase { Order = "o-1", Provider = "bank", StartedUtc = now, NextCheckUtc = now, PreviousLicenceId = "L-host", PreviousRevision = 3 });
            Assert.That(DeveloperHub.IsGivenLicenceCheckDue(now, isLinked: false), Is.False, "not linked");
            Assert.That(DeveloperHub.IsGivenLicenceCheckDue(now, isLinked: true), Is.True);
            var given = await DeveloperHub.FetchGivenLicenceAsync(now, client).ConfigureAwait(false);
            Assert.That(given, Is.EqualTo(new GivenLicenceAnswer(GivenLicenceOutcome.Given, hub.Given)));
            Assert.That(DeveloperHub.ReadState().HostAccountToken, Is.EqualTo("second-token"));
            Assert.That(DeveloperHub.ReadState().Purchase, Is.Not.Null, "the transfer is still awaited");

            // The server's own round polls the purchase with the given plan in use: it isn't taken for the bought one, which comes later.
            DeveloperHub.LicenceFile = given.Licence;
            DeveloperHub.ChangeState(s => s.Request = new DeveloperHubRequest { Id = "r", Token = "t", Status = "open" });
            hub.Licence = LicenceFileOf("L-host", 4);
            hub.AnswerOrder = ("o-1", "awaiting-transfer");
            Assert.That(await DeveloperHub.PollPurchaseAsync(now, client).ConfigureAwait(false), Is.Null);
            Assert.That(DeveloperHub.ReadState().Purchase, Is.Not.Null, "the given plan is not the bought one");
            DeveloperHub.ChangeState(s => s.Purchase!.NextCheckUtc = now);
            hub.Licence = LicenceFileOf("L-host", 5);
            hub.AnswerOrder = ("o-1", "issued");
            Assert.That(await DeveloperHub.PollPurchaseAsync(now, client).ConfigureAwait(false), Is.EqualTo(hub.Licence), "the paid plan");
            Assert.That(DeveloperHub.IsGivenLicenceCheckDue(now.AddHours(23), isLinked: true), Is.False);
            Assert.That(DeveloperHub.IsGivenLicenceCheckDue(now.AddHours(24), isLinked: true), Is.True);
        }
        finally
        {
            DeveloperHub.LicenceFile = null;
        }
    }

    /// <summary>
    /// The host pays late, while the server would ask for the plan only minutes later: the look at the hub's mark, once a minute
    /// for as long as the host pays, makes it ask at once. A bank transfer waits longer and is looked at every five minutes.
    /// </summary>
    /// <param name="provider">How the host pays.</param>
    /// <param name="looksInTenMinutes">The looks in ten minutes without a payment.</param>
    /// <returns>A task.</returns>
    [TestCase("stripe", 10)]
    [TestCase("bank", 2)]
    public async Task APaidPlanArrivesAtOnceAsync(string provider, int looksInTenMinutes)
    {
        using var hub = new StubHub { Mark = """{"all":5,"machines":{}}""" };
        using var client = new HttpClient(hub);
        await DeveloperHub.CheckHostMarkAsync(DateTime.UtcNow, client).ConfigureAwait(false);
        await DeveloperHub.StartCheckoutAsync("standard-year", "aud", "stripe", string.Empty, string.Empty, client: client).ConfigureAwait(false);
        var start = DeveloperHub.ReadState().Purchase!.StartedUtc;
        DeveloperHub.ChangeState(s =>
        {
            s.Purchase!.Provider = provider;
            s.Purchase.NextCheckUtc = start.AddMinutes(15);
        });

        async Task<DateTime?> RoundsAsync(DateTime from, DateTime to)
        {
            for (var at = from; at < to; at = at.AddSeconds(20))
            {
                if (DeveloperHub.IsHostMarkCheckDue(at))
                {
                    await DeveloperHub.CheckHostMarkAsync(at, client).ConfigureAwait(false);
                }

                if (await DeveloperHub.PollPurchaseAsync(at, client).ConfigureAwait(false) is not null)
                {
                    return at;
                }
            }

            return null;
        }

        var looks = hub.Count("/api/host-mark");
        Assert.That(await RoundsAsync(start, start.AddMinutes(10)).ConfigureAwait(false), Is.Null);
        Assert.That((hub.Count("/api/host-mark") - looks, hub.Count("/api/licence")), Is.EqualTo((looksInTenMinutes, 0)), "looking runs no function of the hub");

        var paid = start.AddMinutes(10);
        hub.Licence = "{\"payload\":\"" + Convert.ToBase64String("{\"id\":\"L-new\"}"u8.ToArray()) + "\",\"signature\":\"\"}";
        hub.Mark = $$$"""{"all":5,"machines":{"{{{DeveloperHub.MachineMark("1234567890abcdef")}}}":10}}""";
        var arrived = await RoundsAsync(paid, start.AddMinutes(15).AddSeconds(-20)).ConfigureAwait(false);
        Assert.That(arrived, Is.Not.Null.And.LessThanOrEqualTo(paid.AddMinutes(provider == "bank" ? 5 : 1)));
        Assert.That(hub.Count("/api/licence"), Is.EqualTo(1));
    }

    /// <summary>
    /// The fast looks are only for a host who is paying now: an order which a person reviews, one which waits for more than an
    /// hour and a hub that doesn't answer are looked at every five minutes, and a finished purchase every half hour.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task TheFastLooksEndAsync()
    {
        using var hub = new StubHub { Mark = """{"all":5,"machines":{}}""" };
        using var client = new HttpClient(hub);
        await DeveloperHub.CheckHostMarkAsync(DateTime.UtcNow, client).ConfigureAwait(false);
        await DeveloperHub.StartCheckoutAsync("standard-year", "aud", "stripe", string.Empty, string.Empty, client: client).ConfigureAwait(false);
        var start = DeveloperHub.ReadState().Purchase!.StartedUtc;
        Assert.That(DeveloperHub.IsHostMarkCheckDue(start), Is.True, "a purchase that begins is looked at at once");

        async Task<double> MinutesToNextLookAsync(DateTime at)
        {
            await DeveloperHub.CheckHostMarkAsync(at, client).ConfigureAwait(false);
            var next = at;
            while (!DeveloperHub.IsHostMarkCheckDue(next))
            {
                next = next.AddSeconds(20);
            }

            return (next - at).TotalMinutes;
        }

        Assert.That(await MinutesToNextLookAsync(start).ConfigureAwait(false), Is.EqualTo(1));
        Assert.That(await MinutesToNextLookAsync(start.AddHours(1)).ConfigureAwait(false), Is.EqualTo(5), "nobody pays for an hour");
        DeveloperHub.ChangeState(s => s.Purchase!.HubStatus = "needs-review");
        Assert.That(await MinutesToNextLookAsync(start).ConfigureAwait(false), Is.EqualTo(5), "a person reviews the order");
        DeveloperHub.ChangeState(s => s.Purchase!.HubStatus = string.Empty);
        hub.Mark = null;
        Assert.That(await MinutesToNextLookAsync(start).ConfigureAwait(false), Is.EqualTo(5), "no usable answer");
        hub.Mark = """{"all":5,"machines":{}}""";
        DeveloperHub.CompletePurchase();
        Assert.That(await MinutesToNextLookAsync(start).ConfigureAwait(false), Is.EqualTo(30));
    }

    /// <summary>Money received but not issued: the purchase keeps waiting, shows the review status and asks slowly.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NeedsReviewIsKeptAndAskedSlowlyAsync()
    {
        using var hub = new StubHub();
        using var client = new HttpClient(hub);
        await DeveloperHub.StartCheckoutAsync("folders-2", "aud", "stripe", string.Empty, string.Empty, client: client).ConfigureAwait(false);
        hub.OpenStatus = "needs-review";
        hub.AnswerOrder = ("O9", "needs-review");
        var due = DeveloperHub.ReadState().Purchase!.NextCheckUtc;
        Assert.That(await DeveloperHub.PollPurchaseAsync(due, client).ConfigureAwait(false), Is.Null);
        var purchase = DeveloperHub.ReadState().Purchase!;
        Assert.That(purchase.HubStatus, Is.EqualTo("needs-review"));
        Assert.That(purchase.NextCheckUtc - due, Is.GreaterThanOrEqualTo(TimeSpan.FromMinutes(10)));
        Assert.That(purchase.Attempts, Is.Zero, "the schedule does not run out while a person decides");

        // A reply that names another order does not change this purchase's status.
        hub.OpenStatus = "pending";
        hub.AnswerOrder = ("OTHER", "pending");
        await DeveloperHub.PollPurchaseAsync(purchase.NextCheckUtc, client).ConfigureAwait(false);
        Assert.That(DeveloperHub.ReadState().Purchase!.HubStatus, Is.EqualTo("needs-review"));
    }

    /// <summary>Opening the page or the host's button asks at most once in 30 seconds.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CheckNowIsLimitedAsync()
    {
        using var hub = new StubHub();
        using var client = new HttpClient(hub);
        await DeveloperHub.StartCheckoutAsync("standard-year", "aud", "stripe", "Minh", string.Empty, client: client).ConfigureAwait(false);
        var now = DateTime.UtcNow;
        await DeveloperHub.CheckPurchaseNowAsync(now, client).ConfigureAwait(false);
        await DeveloperHub.CheckPurchaseNowAsync(now.AddSeconds(10), client).ConfigureAwait(false);
        await DeveloperHub.CheckPurchaseNowAsync(now.AddSeconds(31), client).ConfigureAwait(false);
        Assert.That(hub.Count("/api/licence"), Is.EqualTo(2));
    }

    /// <summary>A bank transfer gives the VietQR data and waits hourly (or as the hub says) instead of the short backoff.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task BankTransferWaitsHourlyAsync()
    {
        using var hub = new StubHub();
        using var client = new HttpClient(hub);
        hub.RetryAfter = 3600;
        var checkout = await DeveloperHub.StartCheckoutAsync("standard-year", "vnd", "bank", "Minh", string.Empty, client: client).ConfigureAwait(false);
        Assert.That(checkout.Bank, Is.EqualTo(new HubBankTransfer("970436", string.Empty, "0011001234567", "NGUYEN VAN A", 4_990_000, "HNMO O1A2B3", "O1A2B3")));
        var purchase = DeveloperHub.ReadState().Purchase!;
        Assert.That(purchase.Bank, Is.EqualTo(checkout.Bank), "shown again when the page is opened later");
        Assert.That(purchase.NextCheckUtc - purchase.StartedUtc, Is.EqualTo(TimeSpan.FromHours(1)));
        await DeveloperHub.PollPurchaseAsync(purchase.NextCheckUtc, client).ConfigureAwait(false);
        Assert.That(DeveloperHub.ReadState().Purchase!.NextCheckUtc - purchase.NextCheckUtc, Is.EqualTo(TimeSpan.FromHours(1)));
        await DeveloperHub.PollPurchaseAsync(purchase.StartedUtc + DeveloperHub.BankTransferWait, client).ConfigureAwait(false);
        Assert.That(DeveloperHub.ReadState().Purchase, Is.Null, "after 3 days the host's button and the hourly round remain");
    }

    /// <summary>An open request is asked about hourly for 6 hours, every 6 hours until day 7, then daily; never before the hub's retryAfterSeconds.</summary>
    [Test]
    public void OpenRequestIsAskedLessOverTime()
    {
        var sent = new DateTime(2026, 11, 28, 0, 0, 0, DateTimeKind.Utc);
        DeveloperHub.ChangeState(s => s.Request = new DeveloperHubRequest { Id = "r", Token = "t", SentUtc = sent, Status = "open" });
        Assert.That(DeveloperHub.IsRequestCheckDue(sent.AddMinutes(1)), Is.True);
        DeveloperHub.ChangeState(s => s.Request!.LastCheckUtc = sent.AddHours(2));
        Assert.That(DeveloperHub.IsRequestCheckDue(sent.AddHours(2.5)), Is.False);
        Assert.That(DeveloperHub.IsRequestCheckDue(sent.AddHours(3)), Is.True);
        DeveloperHub.ChangeState(s => s.Request!.LastCheckUtc = sent.AddHours(10));
        Assert.That(DeveloperHub.IsRequestCheckDue(sent.AddHours(13)), Is.False, "every 6 hours after the first 6");
        Assert.That(DeveloperHub.IsRequestCheckDue(sent.AddHours(16)), Is.True);
        DeveloperHub.ChangeState(s => s.Request!.LastCheckUtc = sent.AddDays(8));
        Assert.That(DeveloperHub.IsRequestCheckDue(sent.AddDays(8).AddHours(12)), Is.False, "daily after a week");
        Assert.That(DeveloperHub.IsRequestCheckDue(sent.AddDays(9)), Is.True);
        DeveloperHub.ChangeState(s => s.Request!.NotBeforeUtc = sent.AddDays(10));
        Assert.That(DeveloperHub.IsRequestCheckDue(sent.AddDays(9.5)), Is.False, "the hub's retryAfterSeconds is a minimum");
        DeveloperHub.ChangeState(s => s.Request!.Status = "issued");
        Assert.That(DeveloperHub.IsRequestCheckDue(sent.AddDays(11)), Is.False);
    }

    /// <summary>Near the end of the licence, a server without a linked account asks its answered request again, so a paid renewal arrives by itself.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AnsweredRequestIsAskedAgainForARenewalAsync()
    {
        static string Ending(DateTime day) => JsonSerializer.Serialize(new { payload = Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(new { id = "L-1", expires = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) })) });

        var before = DeveloperHub.LicenceFile;
        try
        {
            var end = DateTime.UtcNow.Date.AddDays(10);
            DeveloperHub.LicenceFile = Ending(end);
            DeveloperHub.ChangeState(s => s.Request = new DeveloperHubRequest { Id = "r", Token = "t", SentUtc = end.AddYears(-1), Status = "issued" });
            Assert.That(DeveloperHub.IsRequestCheckDue(end.AddDays(-4)), Is.False);
            Assert.That(DeveloperHub.IsRequestCheckDue(end.AddDays(-2)), Is.True);
            Assert.That(DeveloperHub.IsRequestCheckDue(end.AddDays(5)), Is.True, "also after the end");
            Assert.That(DeveloperHub.IsRequestCheckDue(end.AddDays(31)), Is.False);
            DeveloperHub.ChangeState(s => s.Request!.LastCheckUtc = end);
            Assert.That(DeveloperHub.IsRequestCheckDue(end.AddHours(3)), Is.False);
            Assert.That(DeveloperHub.IsRequestCheckDue(end.AddHours(6)), Is.True);

            using var hub = new StubHub();
            using var client = new HttpClient(hub);
            Assert.That((await DeveloperHub.FetchLicenceAsync(client).ConfigureAwait(false)).Status, Is.Null, "10 days before the end nothing is asked");
            DeveloperHub.LicenceFile = Ending(DateTime.UtcNow.Date.AddDays(1));
            Assert.That((await DeveloperHub.FetchLicenceAsync(client).ConfigureAwait(false)).Status, Is.Not.Null);
        }
        finally
        {
            DeveloperHub.LicenceFile = before;
        }
    }

    /// <summary>The hub gives the automatic error key with the setup report or the licence answer; the server keeps it.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AutomaticErrorKeyComesFromTheHubAsync()
    {
        using var hub = new StubHub();
        using var client = new HttpClient(hub);
        Assert.That(DeveloperHub.CanForwardAutomaticErrors, Is.False);
        await DeveloperHub.SendSetupAsync(new JsonObject(), client).ConfigureAwait(false);
        Assert.That(hub.Last("/api/setup")!["needAutoErrorKey"]!.GetValue<bool>(), Is.True);
        Assert.That(DeveloperHub.ReadState().AutoErrorKey, Is.EqualTo(StubHub.Key));
        Assert.That(DeveloperHub.CanForwardAutomaticErrors, Is.True, "no host setting needed");

        await DeveloperHub.SendSetupAsync(new JsonObject(), client).ConfigureAwait(false);
        Assert.That(hub.Last("/api/setup")!.ContainsKey("needAutoErrorKey"), Is.False, "asked only while missing");
        Environment.SetEnvironmentVariable("HNMO_AUTO_ERROR_FORWARD_KEY", "short");
        Assert.That(DeveloperHub.CanForwardAutomaticErrors, Is.True, "a broken host setting falls back to the hub's key");
    }

    /// <summary>The trial is issued at once; a second one is refused and remembered.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TrialOnceAsync()
    {
        using var hub = new StubHub();
        using var client = new HttpClient(hub);
        DeveloperHub.FolderCode = "0123456789abcdef";
        DeveloperHub.LegacyFolderCode = "fedcba9876543210";
        var (licence, _, _) = await DeveloperHub.StartTrialAsync("Minh", string.Empty, client).ConfigureAwait(false);
        Assert.That(licence, Is.EqualTo("trial-licence"));
        var sent = hub.Last("/api/licence-trial");
        Assert.That(sent?["folder"]?.GetValue<string>(), Is.EqualTo("0123456789abcdef"));
        Assert.That(sent?["legacyFolder"]?.GetValue<string>(), Is.EqualTo("fedcba9876543210"));
        hub.TrialUsed = true;
        var (again, en, _) = await DeveloperHub.StartTrialAsync("Minh", string.Empty, client).ConfigureAwait(false);
        Assert.That(again, Is.Null);
        Assert.That(en, Does.Contain("already"));
        Assert.That(DeveloperHub.ReadState().TrialUsed, Is.True);
    }

    /// <summary>Trial error codes from the hub produce plain English and Vietnamese answers instead of raw HTTP status text.</summary>
    /// <param name="errorCode">The JSON error code returned by the hub.</param>
    /// <param name="statusCode">The HTTP status code.</param>
    /// <param name="expectedEnFragment">Expected substring in English message.</param>
    /// <param name="expectedViFragment">Expected substring in Vietnamese message.</param>
    /// <returns>The task.</returns>
    [TestCase("folder", HttpStatusCode.BadRequest, "folder", "thư mục")]
    [TestCase("setup-required", HttpStatusCode.BadRequest, "setup", "cài đặt")]
    [TestCase("machine", HttpStatusCode.BadRequest, "computer's id", "Mã máy")]
    [TestCase("unknown request", HttpStatusCode.NotFound, "verified", "xác thực")]
    [TestCase("no trial", HttpStatusCode.NotFound, "not available", "chưa mở")]
    [TestCase("limit", HttpStatusCode.TooManyRequests, "trial requests", "dùng thử")]
    [TestCase("account-required", HttpStatusCode.Unauthorized, "Sign in", "đăng nhập")]
    [TestCase("other-folder", HttpStatusCode.Forbidden, "different folder", "thư mục khác")]
    [TestCase("other-machine", HttpStatusCode.Forbidden, "different computer", "máy khác")]
    [TestCase("busy", HttpStatusCode.ServiceUnavailable, "busy", "đang bận")]
    [TestCase("checkout", HttpStatusCode.BadGateway, "couldn't start", "chưa tạo được")]
    [TestCase("", HttpStatusCode.BadRequest, "couldn't start", "chưa bắt đầu được")]
    public async Task TrialRefusalAnswersArePlainEnAndViAsync(
        string errorCode,
        HttpStatusCode statusCode,
        string expectedEnFragment,
        string expectedViFragment)
    {
        var body = string.IsNullOrEmpty(errorCode) ? """{"message":"bad request"}""" : $$"""{"error":"{{errorCode}}"}""";
        using var hub = new StubHub
        {
            TrialResponse = (statusCode, body),
        };
        using var client = new HttpClient(hub);
        var (licence, en, vi) = await DeveloperHub.StartTrialAsync("Minh", string.Empty, client).ConfigureAwait(false);
        Assert.That(licence, Is.Null);
        Assert.That(en, Does.Contain(expectedEnFragment).IgnoreCase);
        Assert.That(vi, Does.Contain(expectedViFragment).IgnoreCase);
        Assert.That(en, Does.Not.Contain("answered 4"));
        Assert.That(en, Does.Not.Contain("answered 5"));
        Assert.That(vi, Does.Not.Contain("trả lời 4"));
        Assert.That(vi, Does.Not.Contain("trả lời 5"));
        Assert.That(DeveloperHub.ReadState().TrialUsed, Is.False);
    }

    /// <summary>
    /// Verifies that <see cref="DeveloperHub.StartTrialAsync"/> forwards <c>HostAccountToken</c>
    /// and never overwrites a higher-revision running licence.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TrialSendsAccountTokenAndKeepsRunningLicenceAsync()
    {
        using var hub = new StubHub();
        using var client = new HttpClient(hub);
        DeveloperHub.ChangeState(s => s.HostAccountToken = "hub-session-token");

        var currentLicence = LicenceFileOf("L-host", 5);
        var olderTrial = LicenceFileOf("L-host", 1);
        var previousLicence = DeveloperHub.LicenceFile;
        DeveloperHub.LicenceFile = currentLicence;
        try
        {
            var issuedPayload = new JsonObject { ["status"] = "issued", ["licence"] = olderTrial }.ToJsonString();
            hub.TrialResponse = (HttpStatusCode.OK, issuedPayload);
            var (licence, en, vi) = await DeveloperHub.StartTrialAsync("Minh", string.Empty, client).ConfigureAwait(false);
            Assert.That(licence, Is.Null);
            Assert.That(en, Does.Contain("active plan"));
            Assert.That(vi, Does.Contain("đang hoạt động"));
            Assert.That(DeveloperHub.LicenceFile, Is.EqualTo(currentLicence));
            Assert.That(hub.Authorization, Is.EqualTo("Bearer hub-session-token"));
        }
        finally
        {
            DeveloperHub.LicenceFile = previousLicence;
        }
    }

    /// <summary>The VietQR string is the web client's, byte for byte (fixtures made with client/web/src/vietqr.ts).</summary>
    /// <param name="bin">The BIN.</param>
    /// <param name="account">The account.</param>
    /// <param name="name">The holder.</param>
    /// <param name="amount">The amount.</param>
    /// <param name="note">The note.</param>
    /// <param name="expected">What vietqr.ts gives.</param>
    [TestCase("970436", "0011001234567", "NGUYEN VAN A", 1490000, "HNMO L-ab12cd34", "00020101021238570010A00000072701270006970436011300110012345670208QRIBFTTA5303704540714900005802VN5912NGUYEN VAN A62190815HNMO L-ab12cd346304EDA5")]
    [TestCase("970422", "123456789", "Công ty Đồng Hành", 0, "", "00020101021138530010A0000007270123000697042201091234567890208QRIBFTTA53037045802VN5917Cong ty Dong Hanh6304656F")]
    [TestCase(" 970415 ", " 1012345678 ", "Trần   Thị Bích Ngọc rất dài tên quá mức cho phép", 99999.9, "Thanh toán giấy phép HNMO gói Pro năm — mã đơn 2026-11-28-ABCDEF", "00020101021238540010A00000072701240006970415011010123456780208QRIBFTTA53037045405999995802VN5925Tran Thi Bich Ngoc rat da62540850Thanh toan giay phep HNMO goi Pro nam ma don 2026-630441F2")]
    public void VietQrMatchesTheWebClient(string bin, string account, string name, double amount, string note, string expected)
    {
        Assert.That(VietQr.BuildPayload(bin, account, name, (decimal)amount, note), Is.EqualTo(expected));
    }

    /// <summary>
    /// When the hub cannot be reached (HTTP failure or network/timeout exception), <see cref="DeveloperHub.GetPackagesAsync"/>
    /// backs off for <see cref="DeveloperHub.PackageFailureBackoff"/> so repeated visits do not hang on every render.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task UnreachableHubBacksOffBeforeRetryingPackagesAsync()
    {
        using var hub = new StubHub { ThrowNetworkError = true };
        using var client = new HttpClient(hub);
        var now = new DateTime(2026, 11, 28, 2, 0, 0, DateTimeKind.Utc);

        var first = await DeveloperHub.GetPackagesAsync(nowUtc: now, client: client).ConfigureAwait(false);
        Assert.That(first.Ok, Is.False);
        Assert.That(hub.Count("/api/licence-packages"), Is.EqualTo(1));

        // Repeated visits within PackageFailureBackoff return the cached failure without hitting the hub again.
        var second = await DeveloperHub.GetPackagesAsync(nowUtc: now.AddSeconds(30), client: client).ConfigureAwait(false);
        var third = await DeveloperHub.GetPackagesAsync(nowUtc: now.AddMinutes(4), client: client).ConfigureAwait(false);
        Assert.That(second.Ok, Is.False);
        Assert.That(third.Ok, Is.False);
        Assert.That(hub.Count("/api/licence-packages"), Is.EqualTo(1));

        // Once PackageFailureBackoff elapses and the hub is reachable again, the next call succeeds.
        hub.ThrowNetworkError = false;
        var recovered = await DeveloperHub.GetPackagesAsync(nowUtc: now.Add(DeveloperHub.PackageFailureBackoff), client: client).ConfigureAwait(false);
        Assert.That(recovered.Ok, Is.True);
        Assert.That(recovered.Packages, Has.Count.EqualTo(5));
        Assert.That(hub.Count("/api/licence-packages"), Is.EqualTo(2));

        // An expired cache + HTTP 503 also backs off instead of retrying on every visit.
        var afterExpiry = now.Add(DeveloperHub.PackageFailureBackoff).Add(DeveloperHub.PackageCacheAge).AddMinutes(1);
        hub.Fail = true;
        var expiredFailure = await DeveloperHub.GetPackagesAsync(nowUtc: afterExpiry, client: client).ConfigureAwait(false);
        Assert.That(expiredFailure.Donate, Is.Null);
        Assert.That(hub.Count("/api/licence-packages"), Is.EqualTo(3));

        await DeveloperHub.GetPackagesAsync(nowUtc: afterExpiry.AddMinutes(1), client: client).ConfigureAwait(false);
        Assert.That(hub.Count("/api/licence-packages"), Is.EqualTo(3), "backoff prevents immediate re-fetch after expired cache failure");
    }

    private sealed class StubHub : HttpMessageHandler
    {
        public const string Key = "hub-given-key-0123456789abcdefghijkl";

        private readonly List<(string Path, JsonObject? Body)> _calls = [];

        public bool Fail { get; set; }

        public bool ThrowNetworkError { get; set; }

        /// <summary>The hub's mark of the last change; null is an older hub without it.</summary>
        public string? Mark { get; set; }

        public int? RetryAfter { get; set; }

        public string? Licence { get; set; }

        /// <summary>The licence a linked server is given; null refuses it (HTTP 409).</summary>
        public string? Given { get; set; }

        /// <summary>The new sign-in the hub sends with its answer.</summary>
        public string? NewToken { get; set; }

        /// <summary>What happens while the hub answers.</summary>
        public Action? OnGiven { get; set; }

        public string? Authorization { get; private set; }

        public bool TrialUsed { get; set; }

        public (HttpStatusCode Status, string Body)? TrialResponse { get; set; }

        /// <summary>A refusal the checkout answers with (HTTP 409), as JSON.</summary>
        public string? CheckoutRefusal { get; set; }

        /// <summary>The order the licence answer names (id and status), as the hub's poll does.</summary>
        public (string Id, string Status)? AnswerOrder { get; set; }

        /// <summary>When set, the licence answer is still open and carries this order status.</summary>
        public string? OpenStatus { get; set; }

        public int Count(string path) => this._calls.Count(c => c.Path == path);

        public JsonObject? Last(string path) => this._calls.LastOrDefault(c => c.Path == path).Body;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.That(request.RequestUri!.GetLeftPart(UriPartial.Authority), Is.EqualTo(Hub));
            var path = request.RequestUri.AbsolutePath;
            var body = request.Content is null ? null : JsonNode.Parse(await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false)) as JsonObject;
            this._calls.Add((path, body));
            this.Authorization = request.Headers.Authorization?.ToString();
            if (path == "/api/account/host-licence")
            {
                this.OnGiven?.Invoke();
                return this.Given is { } given
                    ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(new JsonObject { ["ok"] = true, ["state"] = "new", ["licence"] = given, ["accountToken"] = this.NewToken, ["retryAfterSeconds"] = this.RetryAfter }.ToJsonString()) }
                    : new HttpResponseMessage(HttpStatusCode.Conflict) { Content = new StringContent("{}") };
            }

            if (this.ThrowNetworkError)
            {
                throw new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout of 30 seconds elapsing.");
            }

            if (path == "/api/host-mark")
            {
                return this.Mark is { } mark
                    ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(mark) }
                    : new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("{}") };
            }

            if (this.Fail)
            {
                return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) { Content = new StringContent("{}") };
            }

            if (path == "/api/licence-trial" && this.TrialResponse is { } trialResponse)
            {
                return new HttpResponseMessage(trialResponse.Status) { Content = new StringContent(trialResponse.Body) };
            }

            var retry = this.RetryAfter is { } r ? $",\"retryAfterSeconds\":{r}" : string.Empty;
            var answer = path switch
            {
                "/api/licence-packages" => """
                    {"packages":[
                      {"id":"folders-2","kind":"addon","addon":"folders","name":{"en":"+2 folders","vi":"+2 folder"},"description":{"en":"More folders"},"addFolders":2,"billing":"once","prices":{"vnd":200000},"order":31},
                      {"id":"folders-bad","kind":"addon","addon":"folders","name":{"en":"x"},"description":{"en":"x"},"addFolders":-3,"billing":"once","prices":{"vnd":1},"order":32},
                      {"id":"players-100","kind":"addon","addon":"players","name":{"en":"+100 players","vi":"+100 người"},"description":{"en":"More players"},"addPlayers":100,"billing":"once","prices":{"vnd":990000},"order":30},
                      {"id":"standard-year","kind":"plan","name":{"en":"Standard","vi":"Tiêu chuẩn"},"description":{"en":"200 players"},"maxPlayers":200,"seasons":["s6","s9","classic","bogus"],"billing":"year","durationDays":365,"prices":{"vnd":4990000,"aud":29900,"eur":1},"highlight":true,"order":20},
                      {"id":"trial-14","kind":"trial","name":{"en":"Trial"},"description":{"en":"14 days"},"maxPlayers":100,"seasons":["s6","s9","arena"],"billing":"once","durationDays":14,"prices":{},"order":10},
                      {"id":"","kind":"plan"},{"id":"x","kind":"other"}
                    ],"providers":{"stripe":true,"payos":false,"bank":true}}
                    """,
                "/api/request" => """{"ok":true,"request":"2026-11-28-abcd1234"}""",
                "/api/licence-checkout" when this.CheckoutRefusal is { } refusal => refusal,
                "/api/licence-checkout" when body?["provider"]?.GetValue<string>() == "bank" =>
                    $$"""{"order":"O1A2B3","bank":{"bin":"970436","account":"0011001234567","accountName":"NGUYEN VAN A"},"amount":4990000,"note":"HNMO O1A2B3"{{retry}}}""",
                "/api/licence-checkout" => """{"order":"O9","url":"https://checkout.example/pay/1"}""",
                "/api/licence" when this.OpenStatus is { } open => new JsonObject
                {
                    ["status"] = "open",
                    ["licence"] = null,
                    ["order"] = new JsonObject { ["id"] = this.AnswerOrder?.Id ?? "O9", ["status"] = open },
                }.ToJsonString(),
                "/api/licence" => this.Licence is { } licence
                    ? new JsonObject
                    {
                        ["status"] = "issued",
                        ["licence"] = licence,
                        ["order"] = this.AnswerOrder is { } o ? new JsonObject { ["id"] = o.Id, ["status"] = o.Status } : null,
                    }.ToJsonString()
                    : $$"""{"status":"open","licence":null{{retry}}}""",
                "/api/licence-trial" => this.TrialUsed ? """{"error":"trial used"}""" : """{"status":"issued","licence":"trial-licence"}""",
                "/api/setup" => $$"""{"ok":true,"autoErrorKey":"{{Key}}"}""",
                _ => "{}",
            };
            var status = (path == "/api/licence-trial" && this.TrialUsed) || (path == "/api/licence-checkout" && this.CheckoutRefusal is not null) ? HttpStatusCode.Conflict : HttpStatusCode.OK;
            return new HttpResponseMessage(status) { Content = new StringContent(answer) };
        }
    }
}
