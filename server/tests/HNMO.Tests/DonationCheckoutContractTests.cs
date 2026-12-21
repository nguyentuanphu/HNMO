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

    /// <summary>Reads <c>donate</c> from <c>/api/licence-packages</c> and hides strip when all methods are off.</summary>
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
    }

    /// <summary>Posts <c>api/donate-checkout</c> for PayOS, Bank, and Stripe without touching <c>api/licence-checkout</c>, <c>api/request</c>, or local state.</summary>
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

        // 1. PayOS Bank QR at 10,000 VND
        var payos = await DeveloperHub.StartDonationCheckoutAsync(10_000, "payos", "Host", "host@example.test", client).ConfigureAwait(false);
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
        Assert.That(hub.DonateRequests.All(r => r["currency"]?.GetValue<string>() == "vnd"), Is.True);
        Assert.That(hub.DonateRequests.All(r => r["machine"]?.GetValue<string>() == "abcdef1234567890"), Is.True);
        Assert.That(hub.DonateRequests.All(r => !r.ContainsKey("request") && !r.ContainsKey("token")), Is.True, "Unrequested hosts must omit request and token.");
        Assert.That(DeveloperHub.ReadState().Request, Is.Null, "Donations must never create licence request state.");
        Assert.That(DeveloperHub.ReadState().Purchase, Is.Null, "Donations must never create licence polling state.");
    }

    /// <summary>When a licence request already exists, donation checkout forwards its request id and token without mutating state.</summary>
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

    private sealed class StubDonateHub : HttpMessageHandler
    {
        public string MethodsJson { get; set; } = """{"qr":true,"transfer":true,"other":true}""";

        public string ExtraDonateJson { get; set; } = string.Empty;

        public (HttpStatusCode Status, string Body)? DonateOverrideResponse { get; set; }

        public int RequestCalls { get; private set; }

        public int LicenceCheckoutCalls { get; private set; }

        public List<JsonObject> DonateRequests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            var raw = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            var body = string.IsNullOrWhiteSpace(raw) ? null : JsonNode.Parse(raw) as JsonObject;

            if (path == "/api/licence-packages")
            {
                var json = $$"""
                {
                  "packages": [],
                  "providers": {"stripe": true, "payos": true, "bank": true},
                  "donate": {
                    "enabled": true,
                    "methods": {{this.MethodsJson}},
                    "amounts": [50000, 100000, 250000],
                    "stripTitle": {"en": "Support HNMO", "vi": "Ủng hộ HNMO"},
                    "stripMessage": {"en": "Help keep updates coming.", "vi": "Chung tay duy trì cập nhật."},
                    "buttonLabel": {"en": "Donate", "vi": "Ủng hộ"},
                    "thankYou": {"en": "Thank you for supporting HNMO!", "vi": "Cảm ơn bạn đã ủng hộ HNMO!"}{{this.ExtraDonateJson}}
                  }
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
