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
        Assert.That(catalogue.Donate.StripTitle.ForCulture(CultureInfo.GetCultureInfo("en-US")), Is.EqualTo("Support HNMO"));
        Assert.That(catalogue.Donate.StripTitle.ForCulture(CultureInfo.GetCultureInfo("vi-VN")), Is.EqualTo("Ủng hộ HNMO"));

        hub.MethodsJson = """{"qr":false,"transfer":false,"other":false}""";
        DeveloperHub.ResetShopCache();
        var allOff = await DeveloperHub.GetPackagesAsync(force: true, nowUtc: new DateTime(2026, 12, 20, 0, 10, 0, DateTimeKind.Utc), client: client).ConfigureAwait(false);
        Assert.That(allOff.Donate, Is.Not.Null);
        Assert.That(allOff.Donate!.ShowStrip, Is.False);
    }

    /// <summary>Posts <c>api/donate-checkout</c> for PayOS, Bank, and Stripe without touching <c>api/licence-checkout</c> or local purchase state.</summary>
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

        // 1. PayOS Bank QR
        var payos = await DeveloperHub.StartDonationCheckoutAsync(50_000, "payos", "Host", "host@example.test", client).ConfigureAwait(false);
        Assert.That(payos.Started, Is.True);
        Assert.That(payos.Url, Is.EqualTo("https://pay.payos.vn/web/donate1"));
        Assert.That(payos.QrCode, Does.StartWith("000201"));

        // 2. Bank transfer
        var bank = await DeveloperHub.StartDonationCheckoutAsync(100_000, "bank", "Host", "host@example.test", client).ConfigureAwait(false);
        Assert.That(bank.Started, Is.True);
        Assert.That(bank.Bank, Is.Not.Null);
        Assert.That(bank.Bank!.Account, Is.EqualTo("0123456789"));
        Assert.That(bank.Bank.Amount, Is.EqualTo(100_000));
        Assert.That(bank.Bank.Note, Is.EqualTo("HNMODN12345"));

        // 3. Stripe Other
        var stripe = await DeveloperHub.StartDonationCheckoutAsync(250_000, "stripe", "Host", "host@example.test", client).ConfigureAwait(false);
        Assert.That(stripe.Started, Is.True);
        Assert.That(stripe.Url, Is.EqualTo("https://checkout.stripe.com/c/pay/cs_test_donate"));

        Assert.That(hub.LicenceCheckoutCalls, Is.EqualTo(0), "Donations must leave /api/licence-checkout untouched.");
        Assert.That(hub.DonateRequests.Count, Is.EqualTo(3));
        Assert.That(hub.DonateRequests.All(r => r["currency"]?.GetValue<string>() == "vnd"), Is.True);
        Assert.That(DeveloperHub.ReadState().Purchase, Is.Null, "Donations must never create licence polling state.");
    }

    private sealed class StubDonateHub : HttpMessageHandler
    {
        public string MethodsJson { get; set; } = """{"qr":true,"transfer":true,"other":true}""";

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
                    "thankYou": {"en": "Thank you for supporting HNMO!", "vi": "Cảm ơn bạn đã ủng hộ HNMO!"}
                  }
                }
                """;
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) };
            }

            if (path == "/api/request")
            {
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
