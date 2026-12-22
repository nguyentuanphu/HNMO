// <copyright file="HostSetupHeardFromTests.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.Web.Tests;

using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using HNMO.GameLogic;

/// <summary>
/// Tests for the optional "How did you hear about HNMO?" (<c>heardFrom</c>) setup field and privacy note (H1).
/// </summary>
[TestFixture]
public class HostSetupHeardFromTests
{
    private string? _previousStateFile;
    private string? _previousHubUrl;
    private string _previousMachineId = string.Empty;
    private string _tempDir = string.Empty;

    /// <summary>Sets up an isolated developer-hub state file and hub URL.</summary>
    [SetUp]
    public void SetUp()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-h1-{Guid.NewGuid():N}");
        Directory.CreateDirectory(this._tempDir);
        this._previousStateFile = DeveloperHub.StateFile;
        this._previousHubUrl = Environment.GetEnvironmentVariable("HNMO_DEVELOPER_HUB");
        this._previousMachineId = DeveloperHub.MachineId;
        DeveloperHub.StateFile = Path.Combine(this._tempDir, "developer-hub.json");
        DeveloperHub.MachineId = "test-machine-id-1234";
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", "https://hub.example.test");
        DeveloperHub.ResetMemoryState();
    }

    /// <summary>Restores static overrides and deletes the temp folder.</summary>
    [TearDown]
    public void TearDown()
    {
        DeveloperHub.StateFile = this._previousStateFile;
        DeveloperHub.MachineId = this._previousMachineId;
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", this._previousHubUrl);
        DeveloperHub.ResetMemoryState();
        if (Directory.Exists(this._tempDir))
        {
            Directory.Delete(this._tempDir, recursive: true);
        }
    }

    /// <summary>Verifies <see cref="DeveloperHub.NormalizeHeardFrom"/> allow-list and blank/unknown handling.</summary>
    [Test]
    public void NormalizeHeardFromEnforcesAllowList()
    {
        Assert.That(DeveloperHub.NormalizeHeardFrom(null), Is.Null);
        Assert.That(DeveloperHub.NormalizeHeardFrom("   "), Is.Null);
        Assert.That(DeveloperHub.NormalizeHeardFrom("FB"), Is.EqualTo("fb"));
        Assert.That(DeveloperHub.NormalizeHeardFrom("yt"), Is.EqualTo("yt"));
        Assert.That(DeveloperHub.NormalizeHeardFrom("google"), Is.EqualTo("google"));
        Assert.That(DeveloperHub.NormalizeHeardFrom("friend"), Is.EqualTo("friend"));
        Assert.That(DeveloperHub.NormalizeHeardFrom("other"), Is.EqualTo("other"));
        Assert.That(DeveloperHub.NormalizeHeardFrom("tiktok"), Is.EqualTo("other"));
    }

    /// <summary>Verifies <c>SendSetupAsync</c> includes <c>heardFrom</c> when set and omits it when blank (negative control).</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task SendSetupAsyncIncludesHeardFromOnlyWhenSetAsync()
    {
        string? capturedBody = null;
        using var client = new HttpClient(new StubHandler(body => capturedBody = body));

        // Negative control: blank / unset HeardFrom must not send heardFrom.
        DeveloperHub.ChangeState(s => s.HeardFrom = null);
        var (ok1, _) = await DeveloperHub.SendSetupAsync(new JsonObject { ["system"] = new JsonObject() }, client).ConfigureAwait(false);
        Assert.That(ok1, Is.True);
        using (var doc1 = JsonDocument.Parse(capturedBody!))
        {
            Assert.That(doc1.RootElement.TryGetProperty("heardFrom", out _), Is.False);
        }

        // Positive case: allow-listed value is sent as heardFrom.
        DeveloperHub.ChangeState(s => s.HeardFrom = "fb");
        var (ok2, _) = await DeveloperHub.SendSetupAsync(new JsonObject { ["system"] = new JsonObject() }, client).ConfigureAwait(false);
        Assert.That(ok2, Is.True);
        using (var doc2 = JsonDocument.Parse(capturedBody!))
        {
            Assert.That(doc2.RootElement.GetProperty("heardFrom").GetString(), Is.EqualTo("fb"));
        }
    }

    /// <summary>Verifies <c>CreateHostAccount.razor</c> and <c>createHostAccount.ts</c> ask only for the account (no long setup fields).</summary>
    [Test]
    public void CreateHostAccountAsksOnlyForAccountWithoutLongSetupForm()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "server", "src", "Web", "AdminPanel", "Pages", "CreateHostAccount.razor")))
        {
            dir = dir.Parent;
        }

        Assert.That(dir, Is.Not.Null, "Repo root not found from test base directory.");
        var razor = File.ReadAllText(Path.Combine(dir!.FullName, "server", "src", "Web", "AdminPanel", "Pages", "CreateHostAccount.razor"));
        Assert.That(razor, Does.Contain("id=\"haGoogleBtn\""));
        Assert.That(razor, Does.Contain("id=\"haOfflineToggle\""));
        Assert.That(razor, Does.Contain("id=\"haName\""));
        Assert.That(razor, Does.Contain("id=\"haPassword\""));
        Assert.That(razor, Does.Contain("id=\"haConfirm\""));
        Assert.That(razor, Does.Not.Contain("id=\"haOptionalDetails\""));
        Assert.That(razor, Does.Not.Contain("id=\"haEmail\""));
        Assert.That(razor, Does.Not.Contain("id=\"haHostName\""));
        Assert.That(razor, Does.Not.Contain("id=\"haHostContact\""));
        Assert.That(razor, Does.Not.Contain("id=\"haHeardFrom\""));
        Assert.That(razor, Does.Not.Contain("id=\"cfgSetupGameAddress\""));
        Assert.That(razor, Does.Not.Contain("id=\"haBrandName\""));
        Assert.That(razor, Does.Not.Contain("id=\"haPrivacyNote\""));

        var script = File.ReadAllText(Path.Combine(dir.FullName, "server", "src", "Web", "AdminPanel", "Scripts", "createHostAccount.ts"));
        Assert.That(script, Does.Not.Contain("haHeardFrom"));
        Assert.That(script, Does.Not.Contain("haEmail"));
        Assert.That(script, Does.Not.Contain("haHostContact"));
        Assert.That(script, Does.Not.Contain("cfgSetupGameAddress"));
        Assert.That(script, Does.Not.Contain("haBrandName"));
    }

    private sealed class StubHandler(Action<string> onBody) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            onBody(body);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"ok\":true}", Encoding.UTF8, "application/json"),
            };
        }
    }
}
