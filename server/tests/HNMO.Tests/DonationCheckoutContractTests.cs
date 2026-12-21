// <copyright file="DonationCheckoutContractTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Threading;
using HNMO.GameLogic;

/// <summary>
/// Contract tests for host donations (<c>i308</c>): reading the hub <c>donate</c> configuration from
/// <c>/api/licence-packages</c> and posting standalone checkouts to <c>/api/donate-checkout</c>.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class DonationCheckoutContractTests
{
    private const string Hub = "http://127.0.0.1:57844";
    private string? _oldHub;
    private string _oldMachine = string.Empty;
    private string? _oldState;
    private DirectoryInfo _dir = null!;

    /// <summary>Sets up an isolated hub state file.</summary>
    [SetUp]
    public void SetUp()
    {
        this._oldHub = Environment.GetEnvironmentVariable("HNMO_DEVELOPER_HUB");
        this._oldMachine = DeveloperHub.MachineId;
        this._oldState = DeveloperHub.StateFile;
        this._dir = Directory.CreateTempSubdirectory();
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", Hub);
        DeveloperHub.MachineId = "abcdef1234567890";
        DeveloperHub.StateFile = Path.Combine(this._dir.FullName, "developer-hub.json");
        DeveloperHub.ResetMemoryState();
        DeveloperHub.ResetShopCache();
    }

    /// <summary>Restores static hub settings.</summary>
    [TearDown]
    public void TearDown()
    {
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", this._oldHub);
        DeveloperHub.MachineId = this._oldMachine;
        DeveloperHub.StateFile = this._oldState;
        DeveloperHub.ResetMemoryState();
        DeveloperHub.ResetShopCache();
        this._dir.Delete(recursive: true);
    }

    /// <summary>Reads <c>donate</c> from <c>/api/licence-packages</c>, enforces string caps, reads persisted <c>minCardVnd</c>, and respects <c>enabled</c> and method toggles.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ReadsDonateSettingsFromPackagesAndRespectsMethodTogglesAsync()
    {
        using var hub = new StubDonateHub();
        using var client = new HttpClient(hub);

        var catalogue = await DeveloperHub.GetPackagesAsync(force: true, nowUtc: new DateTime(2026, 12, 20, 0, 0, 0, DateTimeKind.Utc), client: client).ConfigureAwait(false);
        Assert.That(catalogue.Ok, Is.True);
        Assert.That(catalogue.Donate, Is.Not.Null);
        Assert.That(catalogue.Donate!.ShowStrip, Is.True);
        Assert.That(catalogue.Donate.Amounts, Is.EqualTo(new long[] { 50_000, 100_000, 250_000 }));
        Assert.That(catalogue.Donate.MinCardVnd, Is.EqualTo(20_000), "Defaults to 20,000 VND when omitted by the hub.");
        Assert.That(catalogue.Donate.EffectiveMinCardVnd, Is.EqualTo(20_000));
        Assert.That(catalogue.Donate.StripTitle.ForCulture(CultureInfo.GetCultureInfo("en-US")), Is.EqualTo("Support HNMO"));
        Assert.That(catalogue.Donate.StripTitle.ForCulture(CultureInfo.GetCultureInfo("vi-VN")), Is.EqualTo("Ủng hộ HNMO"));

        hub.ExtraDonateJson = ""","minCardVnd":25000""";
        DeveloperHub.ResetShopCache();
        var customMin = await DeveloperHub.GetPackagesAsync(force: true, nowUtc: new DateTime(2026, 12, 20, 0, 5, 0, DateTimeKind.Utc), client: client).ConfigureAwait(false);
        Assert.That(customMin.Donate!.MinCardVnd, Is.EqualTo(25_000));

        // Even after clearing in-memory cache (simulating process restart), CurrentMinimumCardDonateVnd reads persisted PackagesJson.
        DeveloperHub.ResetShopCache();
        Assert.That(DeveloperHub.CurrentMinimumCardDonateVnd(), Is.EqualTo(25_000));
        var belowCustomCardMin = await DeveloperHub.StartDonationCheckoutAsync(20_000, "stripe", "Host", "host@example.test", client).ConfigureAwait(false);
        Assert.That(belowCustomCardMin.Started, Is.False);
        Assert.That(belowCustomCardMin.Code, Is.EqualTo("amount"));
        Assert.That(belowCustomCardMin.En, Does.Contain("25,000"));
        Assert.That(belowCustomCardMin.Vi, Does.Contain("25.000"));
        Assert.That(hub.DonateRequests.Count, Is.EqualTo(0));

        hub.ExtraDonateJson = string.Empty;
        hub.MethodsJson = """{"qr":false,"transfer":false,"other":false}""";
        DeveloperHub.ResetShopCache();
        var allOff = await DeveloperHub.GetPackagesAsync(force: true, nowUtc: new DateTime(2026, 12, 20, 0, 10, 0, DateTimeKind.Utc), client: client).ConfigureAwait(false);
        Assert.That(allOff.Donate, Is.Not.Null);
        Assert.That(allOff.Donate!.ShowStrip, Is.False);

        hub.MethodsJson = """{"qr":true,"transfer":true,"other":true}""";
        hub.EnabledJson = "false";
        DeveloperHub.ResetShopCache();
        var disabled = await DeveloperHub.GetPackagesAsync(force: true, nowUtc: new DateTime(2026, 12, 20, 0, 15, 0, DateTimeKind.Utc), client: client).ConfigureAwait(false);
        Assert.That(disabled.Donate, Is.Not.Null);
        Assert.That(disabled.Donate!.Enabled, Is.False);
        Assert.That(disabled.Donate.ShowStrip, Is.False);
    }

    /// <summary>Malformed or oversized <c>donate</c> payloads are ignored cleanly without failing package parsing.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MalformedOrOversizedDonateJsonLeavesPackagesIntactWithNullDonateAsync()
    {
        var oversizedTitle = new string('A', 200);
        var cases = new[]
        {
            "null",
            "\"not-an-object\"",
            """{"enabled":"yes","methods":{"qr":true}}""",
            """{"enabled":true,"methods":"invalid"}""",
            """{"enabled":true,"methods":{"qr":true},"stripTitle":{"en":"Hi","vi":""},"stripMessage":{"en":"M","vi":"M"},"buttonLabel":{"en":"B","vi":"B"},"thankYou":{"en":"T","vi":"T"}}""",
            $$$"""{"enabled":true,"methods":{"qr":true},"stripTitle":{"en":"{{{oversizedTitle}}}","vi":"Ủng hộ"},"stripMessage":{"en":"M","vi":"M"},"buttonLabel":{"en":"B","vi":"B"},"thankYou":{"en":"T","vi":"T"}}""",
        };

        var at = new DateTime(2026, 12, 20, 1, 0, 0, DateTimeKind.Utc);
        foreach (var rawDonate in cases)
        {
            using var hub = new StubDonateHub { RawDonateOverrideJson = rawDonate, IncludeSamplePackage = true };
            using var client = new HttpClient(hub);
            DeveloperHub.ResetShopCache();
            at = at.AddMinutes(10);

            var catalogue = await DeveloperHub.GetPackagesAsync(force: true, nowUtc: at, client: client).ConfigureAwait(false);
            Assert.That(catalogue.Ok, Is.True, $"Catalogue must stay Ok for donate={rawDonate}");
            Assert.That(catalogue.Packages, Has.Count.EqualTo(1));
            Assert.That(catalogue.Donate, Is.Null, $"Malformed donate should parse as null: {rawDonate}");
        }
    }

    /// <summary>Posts <c>api/donate-checkout</c> for PayOS, Bank, and Stripe with idempotency keys without touching <c>api/licence-checkout</c>, <c>api/request</c>, or local state.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DonateCheckoutUsesDedicatedEndpointAndIssuesNoPurchaseWaitAsync()
    {
        using var hub = new StubDonateHub();
        using var client = new HttpClient(hub);

        // Reject amounts below 10,000 VND locally before any HTTP call.
        var tooSmall = await DeveloperHub.StartDonationCheckoutAsync(9_999, "bank", "Host", "host@example.test", client).ConfigureAwait(false);
        Assert.That(tooSmall.Started, Is.False);
        Assert.That(tooSmall.Code, Is.EqualTo("amount"));
        Assert.That(hub.DonateRequests.Count, Is.EqualTo(0));

        // Reject Stripe card amounts below 20,000 VND locally (default minCardVnd) while PayOS/bank work at 10,000 VND.
        var stripeTooSmall = await DeveloperHub.StartDonationCheckoutAsync(15_000, "stripe", "Host", "host@example.test", client).ConfigureAwait(false);
        Assert.That(stripeTooSmall.Started, Is.False);
        Assert.That(stripeTooSmall.Code, Is.EqualTo("amount"));
        Assert.That(stripeTooSmall.En, Does.Contain("20,000"));
        Assert.That(stripeTooSmall.Vi, Does.Contain("20.000"));
        Assert.That(hub.DonateRequests.Count, Is.EqualTo(0));

        // 1. PayOS Bank QR at 10,000 VND with explicit idempotency key
        var payos = await DeveloperHub.StartDonationCheckoutAsync(10_000, "payos", "Host", "host@example.test", client, idempotencyKey: "idem_payos_0001").ConfigureAwait(false);
        Assert.That(payos.Started, Is.True);
        Assert.That(payos.Url, Is.EqualTo("https://pay.payos.vn/web/donate1"));
        Assert.That(payos.QrCode, Does.StartWith("000201"));

        // 2. Bank transfer at 10,000 VND
        var bank = await DeveloperHub.StartDonationCheckoutAsync(10_000, "bank", "Host", "host@example.test", client).ConfigureAwait(false);
        Assert.That(bank.Started, Is.True);
        Assert.That(bank.Bank, Is.Not.Null);
        Assert.That(bank.Bank!.Account, Is.EqualTo("0123456789"));
        Assert.That(bank.Bank.Amount, Is.EqualTo(10_000));
        Assert.That(bank.Bank.Note, Is.EqualTo("HNMODN12345"));

        // 3. Stripe Other at 250,000 VND
        var stripe = await DeveloperHub.StartDonationCheckoutAsync(250_000, "stripe", "Host", "host@example.test", client).ConfigureAwait(false);
        Assert.That(stripe.Started, Is.True);
        Assert.That(stripe.Url, Is.EqualTo("https://checkout.stripe.com/c/pay/cs_test_donate"));

        Assert.That(hub.RequestCalls, Is.EqualTo(0), "Donations must never call /api/request.");
        Assert.That(hub.LicenceCheckoutCalls, Is.EqualTo(0), "Donations must leave /api/licence-checkout untouched.");
        Assert.That(hub.DonateRequests.Count, Is.EqualTo(3));
        Assert.That(hub.DonateRequests[0]["idempotencyKey"]?.GetValue<string>(), Is.EqualTo("idem_payos_0001"));
        Assert.That(hub.DonateRequests.All(r => r["idempotencyKey"]?.GetValue<string>() is { Length: >= 8 }), Is.True);
        Assert.That(hub.DonateRequests.All(r => r["currency"]?.GetValue<string>() == "vnd"), Is.True);
        Assert.That(hub.DonateRequests.All(r => r["machine"]?.GetValue<string>() == "abcdef1234567890"), Is.True);
        Assert.That(hub.DonateRequests.All(r => !r.ContainsKey("request") && !r.ContainsKey("token")), Is.True, "Unrequested hosts must omit request and token.");
        Assert.That(DeveloperHub.ReadState().Request, Is.Null, "Donations must never create licence request state.");
        Assert.That(DeveloperHub.ReadState().Purchase, Is.Null, "Donations must never create licence polling state.");
    }

    /// <summary>When a licence request already exists, donation checkout forwards its request id and token over HTTPS/loopback only and never mutates state.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DonateCheckoutIncludesExistingRequestCredentialsWithoutMutatingStateAsync()
    {
        var sentUtc = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
        DeveloperHub.ChangeState(s => s.Request = new DeveloperHubRequest
        {
            Id = "req-existing-1",
            Token = "tok-existing-1",
            Status = "open",
            SentUtc = sentUtc,
        });

        using var hub = new StubDonateHub();
        using var client = new HttpClient(hub);

        var stripe = await DeveloperHub.StartDonationCheckoutAsync(50_000, "stripe", "Host", "host@example.test", client).ConfigureAwait(false);
        Assert.That(stripe.Started, Is.True);
        Assert.That(hub.RequestCalls, Is.EqualTo(0));
        Assert.That(hub.DonateRequests.Count, Is.EqualTo(1));

        var payload = hub.DonateRequests[0];
        Assert.That(payload["request"]?.GetValue<string>(), Is.EqualTo("req-existing-1"));
        Assert.That(payload["token"]?.GetValue<string>(), Is.EqualTo("tok-existing-1"));
        Assert.That(payload["machine"]?.GetValue<string>(), Is.EqualTo("abcdef1234567890"));
        Assert.That(payload["currency"]?.GetValue<string>(), Is.EqualTo("vnd"));
        Assert.That(payload["amount"]?.GetValue<long>(), Is.EqualTo(50_000));
        Assert.That(payload["provider"]?.GetValue<string>(), Is.EqualTo("stripe"));

        // Over non-HTTPS non-loopback Hub URLs, Request.Token must never be sent in cleartext.
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", "http://hub.example.test");
        var remoteInsecure = await DeveloperHub.StartDonationCheckoutAsync(50_000, "stripe", "Host", "host@example.test", client).ConfigureAwait(false);
        Assert.That(remoteInsecure.Started, Is.True);
        Assert.That(hub.DonateRequests[1].ContainsKey("request"), Is.False);
        Assert.That(hub.DonateRequests[1].ContainsKey("token"), Is.False);

        var state = DeveloperHub.ReadState();
        Assert.That(state.Request, Is.Not.Null);
        Assert.That(state.Request!.Id, Is.EqualTo("req-existing-1"));
        Assert.That(state.Request.Token, Is.EqualTo("tok-existing-1"));
        Assert.That(state.Request.Status, Is.EqualTo("open"));
        Assert.That(state.Request.SentUtc, Is.EqualTo(sentUtc));
        Assert.That(state.Purchase, Is.Null);
    }

    /// <summary>Maps hub <c>card-minimum</c> refusal (400 with <c>minCardVnd</c>) to the localized EN/VI minimum-amount message.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DonateCheckoutMapsHubCardMinimumRefusalToLocalizedMessageAsync()
    {
        using var hub = new StubDonateHub
        {
            DonateOverrideResponse = (HttpStatusCode.BadRequest, """{"error":"card-minimum","minCardVnd":25000}"""),
        };
        using var client = new HttpClient(hub);

        var refusal = await DeveloperHub.StartDonationCheckoutAsync(20_000, "stripe", "Host", "host@example.test", client).ConfigureAwait(false);
        Assert.That(refusal.Started, Is.False);
        Assert.That(refusal.Code, Is.EqualTo("card-minimum"));
        Assert.That(refusal.En, Does.Contain("25,000 VND"));
        Assert.That(refusal.Vi, Does.Contain("25.000 VND"));
        Assert.That(hub.DonateRequests.Count, Is.EqualTo(1));
    }

    /// <summary>Validates over-max amounts, unsupported providers, and all Hub refusal codes in English and Vietnamese.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DonateCheckoutValidatesOverMaxUnsupportedProviderAndHubRefusalsAsync()
    {
        using var hub = new StubDonateHub();
        using var client = new HttpClient(hub);

        var tooLarge = await DeveloperHub.StartDonationCheckoutAsync(DeveloperHub.MaximumDonateVnd + 1, "bank", "Host", "host@example.test", client).ConfigureAwait(false);
        Assert.That(tooLarge.Started, Is.False);
        Assert.That(tooLarge.Code, Is.EqualTo("amount"));
        Assert.That(tooLarge.En, Is.EqualTo("Enter an amount of at most 500,000,000 VND."));
        Assert.That(tooLarge.Vi, Is.EqualTo("Hãy nhập số tiền tối đa 500.000.000 VND."));

        foreach (var badProvider in new[] { "crypto", string.Empty, "PAYOS" })
        {
            var unsupported = await DeveloperHub.StartDonationCheckoutAsync(50_000, badProvider, "Host", "host@example.test", client).ConfigureAwait(false);
            Assert.That(unsupported.Started, Is.False);
            Assert.That(unsupported.Code, Is.EqualTo("provider"));
            Assert.That(unsupported.En, Does.Contain("Unsupported"));
            Assert.That(unsupported.Vi, Does.Contain("không hợp lệ"));
        }

        Assert.That(hub.DonateRequests, Is.Empty, "Invalid local inputs must never reach the hub.");

        var refusalCases = new (string Body, string ExpectedCode, string EnPart, string ViPart)[]
        {
            ("""{"error":"donation-disabled"}""", "donation-disabled", "turned off", "đang tắt"),
            ("""{"error":"method-disabled"}""", "method-disabled", "turned off", "đang tắt"),
            ("""{"error":"offline"}""", "offline", "not configured", "chưa được cấu hình"),
            ("""{"error":"busy"}""", "busy", "busy", "đang bận"),
            ("""{"error":"amount"}""", "amount", "between 10,000 and 500,000,000 VND", "từ 10.000 đến 500.000.000 VND"),
            ("""{"error":"amount","maxVnd":100000000}""", "amount", "at most 100,000,000 VND", "tối đa 100.000.000 VND"),
        };

        foreach (var (body, expectedCode, enPart, viPart) in refusalCases)
        {
            hub.DonateOverrideResponse = (HttpStatusCode.BadRequest, body);
            var refusal = await DeveloperHub.StartDonationCheckoutAsync(50_000, "payos", "Host", "host@example.test", client).ConfigureAwait(false);
            Assert.That(refusal.Started, Is.False);
            Assert.That(refusal.Code, Is.EqualTo(expectedCode));
            Assert.That(refusal.En, Does.Contain(enPart));
            Assert.That(refusal.Vi, Does.Contain(viPart));
        }
    }

    /// <summary>Rejects unsafe URLs, missing payloads, oversized/URL QR payloads, malformed bank JSON, and mismatched bank amounts.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DonateCheckoutEnforcesUrlAllowlistQrBoundsAndBankAmountIntegrityAsync()
    {
        using var hub = new StubDonateHub();
        using var client = new HttpClient(hub);

        // 1. Unsafe URLs rejected for Stripe and PayOS (HTTP, UserInfo, empty-userinfo authority, custom port, disallowed/swapped host).
        var badStripeUrls = new[]
        {
            "http://checkout.stripe.com/c/pay/1",
            "https://user:pass\u0040checkout.stripe.com/c/pay/1",
            "https://\u0040checkout.stripe.com/c/pay/1",
            "https://checkout.stripe.com:8443/c/pay/1",
            "https://evil.example/c/pay/1",
            "https://pay.payos.vn/web/wrong-provider",
            "javascript:alert(1)",
        };
        foreach (var badUrl in badStripeUrls)
        {
            hub.DonateOverrideResponse = (HttpStatusCode.OK, $$"""{"order":"s1","url":"{{badUrl}}"}""");
            var rejected = await DeveloperHub.StartDonationCheckoutAsync(50_000, "stripe", "Host", "host@example.test", client).ConfigureAwait(false);
            Assert.That(rejected.Started, Is.False, $"Stripe URL must be rejected: {badUrl}");
            Assert.That(rejected.Url, Is.Null);
        }

        // 2. Stripe missing URL (even if qrCode is present) fails.
        hub.DonateOverrideResponse = (HttpStatusCode.OK, """{"order":"s2","qrCode":"00020101021238570010A000000727"}""");
        var stripeNoUrl = await DeveloperHub.StartDonationCheckoutAsync(50_000, "stripe", "Host", "host@example.test", client).ConfigureAwait(false);
        Assert.That(stripeNoUrl.Started, Is.False);

        // 3. PayOS missing both URL and qrCode fails; qrCode-only and url-only both succeed; oversized or URL qrCode is rejected.
        hub.DonateOverrideResponse = (HttpStatusCode.OK, """{"order":"p-empty"}""");
        var payosEmpty = await DeveloperHub.StartDonationCheckoutAsync(50_000, "payos", "Host", "host@example.test", client).ConfigureAwait(false);
        Assert.That(payosEmpty.Started, Is.False);

        hub.DonateOverrideResponse = (HttpStatusCode.OK, """{"order":"p-qr","qrCode":"00020101021238570010A000000727"}""");
        var payosQrOnly = await DeveloperHub.StartDonationCheckoutAsync(50_000, "payos", "Host", "host@example.test", client).ConfigureAwait(false);
        Assert.That(payosQrOnly.Started, Is.True);
        Assert.That(payosQrOnly.Url, Is.Null);
        Assert.That(payosQrOnly.QrCode, Is.EqualTo("00020101021238570010A000000727"));

        hub.DonateOverrideResponse = (HttpStatusCode.OK, """{"order":"p-url","url":"https://pay.payos.vn/web/only"}""");
        var payosUrlOnly = await DeveloperHub.StartDonationCheckoutAsync(50_000, "payos", "Host", "host@example.test", client).ConfigureAwait(false);
        Assert.That(payosUrlOnly.Started, Is.True);
        Assert.That(payosUrlOnly.Url, Is.EqualTo("https://pay.payos.vn/web/only"));
        Assert.That(payosUrlOnly.QrCode, Is.Null);

        var oversizedQr = "000201" + new string('9', DeveloperHub.MaxDonationQrPayloadLength + 10);
        hub.DonateOverrideResponse = (HttpStatusCode.OK, $$"""{"order":"p-big","qrCode":"{{oversizedQr}}"}""");
        var payosOversized = await DeveloperHub.StartDonationCheckoutAsync(50_000, "payos", "Host", "host@example.test", client).ConfigureAwait(false);
        Assert.That(payosOversized.Started, Is.False);
        Assert.That(payosOversized.QrCode, Is.Null);

        hub.DonateOverrideResponse = (HttpStatusCode.OK, """{"order":"p-urlqr","qrCode":"https://pay.payos.vn/web/not-emvco"}""");
        var payosUrlInQr = await DeveloperHub.StartDonationCheckoutAsync(50_000, "payos", "Host", "host@example.test", client).ConfigureAwait(false);
        Assert.That(payosUrlInQr.Started, Is.False);

        // 4. Bank transfer rejects mismatched amount and never falls through to a stray HTTPS url when bank JSON is malformed.
        hub.DonateOverrideResponse = (HttpStatusCode.OK, """{"order":"b-mismatch","bank":{"bin":"970436","name":"VCB","account":"0123456789","accountName":"DONATE"},"amount":500000,"note":"HNMODN1"}""");
        var bankMismatch = await DeveloperHub.StartDonationCheckoutAsync(50_000, "bank", "Host", "host@example.test", client).ConfigureAwait(false);
        Assert.That(bankMismatch.Started, Is.False);
        Assert.That(bankMismatch.Bank, Is.Null);
        Assert.That(bankMismatch.En, Does.Contain("invalid bank transfer"));
        Assert.That(bankMismatch.Vi, Does.Contain("không hợp lệ"));

        hub.DonateOverrideResponse = (HttpStatusCode.OK, """{"order":"b-malformed","bank":{"bin":"bad","account":""},"amount":50000,"note":"HNMODN1","url":"https://checkout.stripe.com/c/pay/stray"}""");
        var bankFallthrough = await DeveloperHub.StartDonationCheckoutAsync(50_000, "bank", "Host", "host@example.test", client).ConfigureAwait(false);
        Assert.That(bankFallthrough.Started, Is.False);
        Assert.That(bankFallthrough.Url, Is.Null);
        Assert.That(bankFallthrough.Bank, Is.Null);
    }

    /// <summary>Clears stale <c>donate</c> settings on 5xx or timeout/unreachable fetches while keeping cached licence packages intact.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task StaleDonateCacheHidesWhenHubReturns5xxOrTimesOutWhilePackagesRemainCachedAsync()
    {
        using var hub = new StubDonateHub { IncludeSamplePackage = true };
        using var client = new HttpClient(hub);
        var t0 = new DateTime(2026, 12, 20, 2, 0, 0, DateTimeKind.Utc);

        var initial = await DeveloperHub.GetPackagesAsync(force: true, nowUtc: t0, client: client).ConfigureAwait(false);
        Assert.That(initial.Ok, Is.True);
        Assert.That(initial.Packages, Has.Count.EqualTo(1));
        Assert.That(initial.Donate, Is.Not.Null);
        Assert.That(initial.Donate!.ShowStrip, Is.True);

        // Hub returns 503 on refresh: packages stay cached, but stale donate strip hides immediately and across restart.
        hub.PackagesFailureStatus = HttpStatusCode.ServiceUnavailable;
        var after503 = await DeveloperHub.GetPackagesAsync(force: true, nowUtc: t0.AddMinutes(6), client: client).ConfigureAwait(false);
        Assert.That(after503.Ok, Is.True);
        Assert.That(after503.Packages, Has.Count.EqualTo(1));
        Assert.That(after503.Donate, Is.Null);

        DeveloperHub.ResetShopCache();
        var afterRestart = await DeveloperHub.GetPackagesAsync(force: false, nowUtc: t0.AddMinutes(7), client: client).ConfigureAwait(false);
        Assert.That(afterRestart.Ok, Is.True);
        Assert.That(afterRestart.Packages, Has.Count.EqualTo(1));
        Assert.That(afterRestart.Donate, Is.Null);

        // Hub recovers, then times out on checkout and next package refresh.
        hub.PackagesFailureStatus = null;
        var recovered = await DeveloperHub.GetPackagesAsync(force: true, nowUtc: t0.AddMinutes(15), client: client).ConfigureAwait(false);
        Assert.That(recovered.Donate?.ShowStrip, Is.True);

        hub.ThrowTimeout = true;
        var checkoutTimeout = await DeveloperHub.StartDonationCheckoutAsync(50_000, "payos", "Host", "host@example.test", client).ConfigureAwait(false);
        Assert.That(checkoutTimeout.Started, Is.False);
        Assert.That(checkoutTimeout.En, Does.Contain("can't be reached"));
        Assert.That(checkoutTimeout.Vi, Does.Contain("Không kết nối được hub"));

        // Even within the 6h window without force, FirstHubUnreachableUtc hides stale donate immediately.
        var cachedWhileUnreachable = await DeveloperHub.GetPackagesAsync(force: false, nowUtc: t0.AddMinutes(16), client: client).ConfigureAwait(false);
        Assert.That(cachedWhileUnreachable.Ok, Is.True);
        Assert.That(cachedWhileUnreachable.Packages, Has.Count.EqualTo(1));
        Assert.That(cachedWhileUnreachable.Donate, Is.Null);

        hub.ThrowTimeout = false;
        hub.DonateOverrideResponse = (HttpStatusCode.InternalServerError, """{"error":"internal"}""");
        var checkout500 = await DeveloperHub.StartDonationCheckoutAsync(50_000, "stripe", "Host", "host@example.test", client).ConfigureAwait(false);
        Assert.That(checkout500.Started, Is.False);
        Assert.That(checkout500.En, Does.Contain("500"));
        Assert.That(checkout500.Vi, Does.Contain("500"));
    }

    private sealed class StubDonateHub : HttpMessageHandler
    {
        public string EnabledJson { get; set; } = "true";

        public string MethodsJson { get; set; } = """{"qr":true,"transfer":true,"other":true}""";

        public string ExtraDonateJson { get; set; } = string.Empty;

        public string? RawDonateOverrideJson { get; set; }

        public bool IncludeSamplePackage { get; set; }

        public HttpStatusCode? PackagesFailureStatus { get; set; }

        public bool ThrowTimeout { get; set; }

        public (HttpStatusCode Status, string Body)? DonateOverrideResponse { get; set; }

        public int RequestCalls { get; private set; }

        public int LicenceCheckoutCalls { get; private set; }

        public List<JsonObject> DonateRequests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (this.ThrowTimeout)
            {
                throw new TaskCanceledException("Simulated hub timeout.");
            }

            var path = request.RequestUri!.AbsolutePath;
            var raw = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            var body = string.IsNullOrWhiteSpace(raw) ? null : JsonNode.Parse(raw) as JsonObject;

            if (path == "/api/licence-packages")
            {
                if (this.PackagesFailureStatus is { } failStatus)
                {
                    return new HttpResponseMessage(failStatus) { Content = new StringContent("""{"error":"unavailable"}""") };
                }

                var packagesJson = this.IncludeSamplePackage
                    ? """[{"id":"starter-year","kind":"plan","name":{"en":"Starter","vi":"Khởi đầu"},"maxPlayers":50,"seasons":["s6"],"billing":"year","prices":{"vnd":1000000},"order":1}]"""
                    : "[]";
                var donateJson = this.RawDonateOverrideJson ?? $$"""
                  {
                    "enabled": {{this.EnabledJson}},
                    "methods": {{this.MethodsJson}},
                    "amounts": [50000, 100000, 250000],
                    "stripTitle": {"en": "Support HNMO", "vi": "Ủng hộ HNMO"},
                    "stripMessage": {"en": "Help keep updates coming.", "vi": "Chung tay duy trì cập nhật."},
                    "buttonLabel": {"en": "Donate", "vi": "Ủng hộ"},
                    "thankYou": {"en": "Thank you for supporting HNMO!", "vi": "Cảm ơn bạn đã ủng hộ HNMO!"}{{this.ExtraDonateJson}}
                  }
                """;
                var json = $$"""
                {
                  "packages": {{packagesJson}},
                  "providers": {"stripe": true, "payos": true, "bank": true},
                  "donate": {{donateJson}}
                }
                """;
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) };
            }

            if (path == "/api/request")
            {
                this.RequestCalls++;
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"request":"req-donate-1","status":"open"}""") };
            }

            if (path == "/api/licence-checkout")
            {
                this.LicenceCheckoutCalls++;
                return new HttpResponseMessage(HttpStatusCode.InternalServerError);
            }

            if (path == "/api/donate-checkout")
            {
                if (body is not null)
                {
                    this.DonateRequests.Add(body);
                }

                if (this.DonateOverrideResponse is { } overrideResponse)
                {
                    return new HttpResponseMessage(overrideResponse.Status) { Content = new StringContent(overrideResponse.Body) };
                }

                var provider = body?["provider"]?.GetValue<string>();
                var amount = body?["amount"]?.GetValue<long>() ?? 0;
                var json = provider switch
                {
                    "bank" => $$"""{"order":"don-bank-1","bank":{"bin":"970436","name":"Vietcombank","account":"0123456789","accountName":"NGUYEN VAN DONATE"},"amount":{{amount}},"note":"HNMODN12345"}""",
                    "payos" => """{"order":"don-payos-1","url":"https://pay.payos.vn/web/donate1","qrCode":"00020101021238570010A00000072701270006970436011301234567890208QRIBFTTA53037045405500005802VN6304ABCD"}""",
                    "stripe" => """{"order":"don-stripe-1","url":"https://checkout.stripe.com/c/pay/cs_test_donate"}""",
                    _ => """{"error":"provider"}""",
                };
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) };
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }
    }
}
