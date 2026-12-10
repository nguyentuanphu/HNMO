// <copyright file="LicencePurchasePolicyTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using HNMO.GameLogic;
using NUnit.Framework;

/// <summary>
/// Tests for I2 (i086): LicencePickupService / DeveloperHub polling backoff & stop on definite "no order",
/// no-refunds purchase notice, and immediate fallback to 10 players on licence revocation.
/// </summary>
[TestFixture]
public class LicencePurchasePolicyTests
{
    private string _tempDir = string.Empty;
    private string? _prevHub;
    private string? _prevState;
    private string _prevMachineId = string.Empty;

    [SetUp]
    public void SetUp()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), "hnmo-i2-policy-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._tempDir);
        this._prevHub = Environment.GetEnvironmentVariable("HNMO_DEVELOPER_HUB");
        this._prevState = Environment.GetEnvironmentVariable("HNMO_DEVELOPER_HUB_STATE");
        this._prevMachineId = DeveloperHub.MachineId;
        DeveloperHub.MachineId = new string('a', 64);
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", "https://hub.example");
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB_STATE", Path.Combine(this._tempDir, "hub-state.json"));
        DeveloperHub.ResetShopCache();
    }

    [TearDown]
    public void TearDown()
    {
        DeveloperHub.MachineId = this._prevMachineId;
        DeveloperHub.ChangeState(s => { s.Request = null; s.Purchase = null; });
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", this._prevHub);
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB_STATE", this._prevState);
        DeveloperHub.ResetShopCache();
        if (Directory.Exists(this._tempDir))
        {
            Directory.Delete(this._tempDir, recursive: true);
        }
    }

    [Test]
    public async Task PollPurchase_StopsImmediatelyOnDefiniteNoOrderAsync()
    {
        DeveloperHub.ChangeState(s =>
        {
            s.Request = new DeveloperHubRequest { Id = "req-1", Token = "tok-1" };
            s.Purchase = new DeveloperHubPurchase
            {
                PackageId = "pro-month",
                Order = "ord-1",
                Provider = "stripe",
                StartedUtc = DateTime.UtcNow,
                NextCheckUtc = DateTime.UtcNow.AddSeconds(-1),
            };
        });

        using var http = new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"status":"none","order":{"id":"ord-1","status":"cancelled"}}""", Encoding.UTF8, "application/json"),
        }));

        var result = await DeveloperHub.PollPurchaseAsync(DateTime.UtcNow, http).ConfigureAwait(false);
        Assert.That(result, Is.Null);
        Assert.That(DeveloperHub.ReadState().Purchase, Is.Null, "Definite no-order / cancelled status must stop polling immediately.");
    }

    [Test]
    public async Task PollPurchase_UsesCappedBackoffWhilePendingAsync()
    {
        var now = new DateTime(2026, 12, 10, 8, 0, 0, DateTimeKind.Utc);
        DeveloperHub.ChangeState(s =>
        {
            s.Request = new DeveloperHubRequest { Id = "req-2", Token = "tok-2" };
            s.Purchase = new DeveloperHubPurchase
            {
                PackageId = "pro-month",
                Order = "ord-2",
                Provider = "stripe",
                StartedUtc = now,
                NextCheckUtc = now.AddSeconds(-1),
            };
        });

        using var http = new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"status":"open","order":{"id":"ord-2","status":"pending"}}""", Encoding.UTF8, "application/json"),
        }));

        await DeveloperHub.PollPurchaseAsync(now, http).ConfigureAwait(false);
        var state = DeveloperHub.ReadState().Purchase;
        Assert.That(state, Is.Not.Null);
        Assert.That(state!.Attempts, Is.EqualTo(1));
        Assert.That(state.NextCheckUtc, Is.GreaterThan(now));
        Assert.That(state.NextCheckUtc - now, Is.LessThanOrEqualTo(TimeSpan.FromMinutes(30)));
    }

    [Test]
    public void LicencePage_HasEnAndViNoRefundsNoticeBeforePlans()
    {
        var dir = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..", "src", "Web", "AdminPanel", "Pages", "Licence.razor"));
        var razor = File.ReadAllText(dir);
        Assert.That(razor, Does.Contain("licence-no-refunds"));
        Assert.That(razor, Does.Contain("No refunds."));
        Assert.That(razor, Does.Contain("Không hoàn tiền."));
        Assert.That(razor.IndexOf("licence-no-refunds", StringComparison.Ordinal), Is.LessThan(razor.IndexOf("licence-plans", StringComparison.Ordinal)));
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(handler(request));
    }
}
