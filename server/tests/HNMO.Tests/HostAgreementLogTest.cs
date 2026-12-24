// <copyright file="HostAgreementLogTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Threading;
using HNMO.GameLogic;
using HNMO.Interfaces;

/// <summary>
/// The host agreement (owner, 2026-12-24): its approved text, the evidence in the save folder, and sending it to the hub.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class HostAgreementLogTest
{
    private const string Hub = "http://127.0.0.1:57844";
    private static readonly DateTime Now = new(2026, 12, 25, 1, 0, 0, DateTimeKind.Utc);

    private DirectoryInfo _dir = null!;
    private string? _oldHub;
    private string? _oldState;
    private string _oldMachine = string.Empty;

    private string Save => this._dir.FullName;

    /// <summary>A save folder and a hub of its own.</summary>
    [SetUp]
    public void SetUp()
    {
        this._dir = Directory.CreateTempSubdirectory("hnmo-agreement-");
        this._oldHub = Environment.GetEnvironmentVariable("HNMO_DEVELOPER_HUB");
        this._oldState = DeveloperHub.StateFile;
        this._oldMachine = DeveloperHub.MachineId;
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", Hub);
        DeveloperHub.MachineId = "1234567890abcdef";
        DeveloperHub.StateFile = Path.Combine(this.Save, "developer-hub.json");
        DeveloperHub.ResetMemoryState();
    }

    /// <summary>Gives the test run its settings back.</summary>
    [TearDown]
    public void TearDown()
    {
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", this._oldHub);
        DeveloperHub.MachineId = this._oldMachine;
        DeveloperHub.StateFile = this._oldState;
        DeveloperHub.ResetMemoryState();
        this._dir.Delete(recursive: true);
    }

    /// <summary>The bytes the owner approved: a changed word needs a new version and new files.</summary>
    /// <param name="language">The language.</param>
    /// <param name="hash">The hash of the approved file.</param>
    [TestCase("en", "7fccd7d3dc2c4a47b0133516e3b6764a52676cc88792d0b43d3bc470d8b779f1")]
    [TestCase("vi", "5f37174efca18f71e9fbc2808e7d3595603c319acdbc426a8c7309ea87e4b076")]
    public void TheApprovedTextIsPinned(string language, string hash)
    {
        var text = HostAgreement.Text(language);
        Assert.That(HostAgreement.Version, Is.EqualTo("2026-12-24"));
        Assert.That((text.Language, text.Hash), Is.EqualTo((language, hash)));
        Assert.That(text.Points, Has.Count.EqualTo(10));
        Assert.That(text.Points.Select((point, index) => point.StartsWith($"{index + 1}.", StringComparison.Ordinal)), Has.All.True);

        // What is hashed is what is shown: the lines put together again are the file.
        var shown = string.Join('\n', [text.Heading, .. text.Points, text.AcceptSentence]);
        var hashes = new[] { shown, shown + "\n" }.Select(s => Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(s))));
        Assert.That(hashes, Does.Contain(hash));
    }

    /// <summary>Only a ticked box under the current version, in a language of the text, counts.</summary>
    [Test]
    public void OnlyTheCurrentTextCanBeAccepted()
    {
        Assert.That(HostAgreement.Check(false, HostAgreement.Version, "en"), Is.EqualTo(HostAgreementCheck.NotAccepted));
        Assert.That(HostAgreement.Check(true, "2026-12-10", "en"), Is.EqualTo(HostAgreementCheck.Outdated));
        Assert.That(HostAgreement.Check(true, null, "en"), Is.EqualTo(HostAgreementCheck.Outdated));
        Assert.That(HostAgreement.Check(true, HostAgreement.Version, null), Is.EqualTo(HostAgreementCheck.Outdated));
        Assert.That(HostAgreement.Check(true, HostAgreement.Version, "vi-VN"), Is.EqualTo(HostAgreementCheck.Accepted));
    }

    /// <summary>One line per acceptance, with these fields and no others; earlier lines are never rewritten.</summary>
    [Test]
    public void EachAcceptanceAddsOneLine()
    {
        Assert.That(HostAgreementLog.FindCurrent(this.Save), Is.Null);
        var first = HostAgreementAcceptance.OfCurrentText("vi", HostAgreementVia.Google, "chủ", new DateTimeOffset(2026, 12, 24, 20, 0, 0, TimeSpan.FromHours(11)));
        HostAgreementLog.Append(this.Save, first);
        var before = File.ReadAllBytes(HostAgreementLog.PathIn(this.Save));
        HostAgreementLog.Append(this.Save, HostAgreementAcceptance.OfCurrentText("en", HostAgreementVia.Update, "admin"));

        Assert.That(File.ReadAllBytes(HostAgreementLog.PathIn(this.Save)).Take(before.Length), Is.EqualTo(before));
        var lines = File.ReadAllLines(HostAgreementLog.PathIn(this.Save));
        Assert.That(lines, Has.Length.EqualTo(2));
        var json = JsonNode.Parse(lines[0])!.AsObject();
        Assert.That(json.Select(p => p.Key), Is.EqualTo(new[] { "id", "acceptedAtUtc", "version", "language", "textHash", "via", "accountName" }));
        Assert.That(json["acceptedAtUtc"]!.GetValue<string>(), Does.StartWith("2026-12-24T09:00:00").And.EndsWith("Z"));
        Assert.That(json["textHash"]!.GetValue<string>(), Is.EqualTo(HostAgreement.Text("vi").Hash));
        Assert.That(HostAgreementLog.Read(this.Save)[0], Is.EqualTo(first));
        Assert.That(HostAgreementLog.FindCurrent(this.Save)!.AccountName, Is.EqualTo("admin"));
    }

    /// <summary>Another season's process sees a new acceptance at once, and many writers lose no line.</summary>
    [Test]
    public void AllSeasonsShareTheLog()
    {
        Assert.That(HostAgreementLog.FindCurrent(this.Save), Is.Null);
        var line = new JsonObject
        {
            ["id"] = Guid.NewGuid().ToString(),
            ["acceptedAtUtc"] = "2026-12-24T09:00:00Z",
            ["version"] = HostAgreement.Version,
            ["language"] = "en",
            ["textHash"] = HostAgreement.Text("en").Hash,
            ["via"] = "update",
            ["accountName"] = "other-season",
        };
        File.AppendAllText(HostAgreementLog.PathIn(this.Save), line.ToJsonString() + "\n");
        Assert.That(HostAgreementLog.FindCurrent(this.Save)?.AccountName, Is.EqualTo("other-season"));

        Parallel.For(0, 20, i => HostAgreementLog.Append(this.Save, HostAgreementAcceptance.OfCurrentText("en", HostAgreementVia.Update, $"a{i}"), TimeSpan.FromSeconds(60)));
        Assert.That(HostAgreementLog.Read(this.Save), Has.Count.EqualTo(21));
    }

    /// <summary>An older version or another text is no acceptance of the current one.</summary>
    [Test]
    public void AnotherVersionOrTextDoesNotCount()
    {
        var current = HostAgreementAcceptance.OfCurrentText("en", HostAgreementVia.Offline, "admin");
        HostAgreementLog.Append(this.Save, current with { Id = Guid.NewGuid(), Version = "2026-12-10" });
        HostAgreementLog.Append(this.Save, current with { Id = Guid.NewGuid(), TextHash = new string('0', 64) });
        Assert.That(HostAgreementLog.FindCurrent(this.Save), Is.Null);
        HostAgreementLog.Append(this.Save, current);
        Assert.That(HostAgreementLog.FindCurrent(this.Save), Is.EqualTo(current));
    }

    /// <summary>A line cut off by a power failure takes no other line with it.</summary>
    [Test]
    public void AHalfLineIsPassedOver()
    {
        File.WriteAllText(HostAgreementLog.PathIn(this.Save), "{\"id\":\"1234");
        var acceptance = HostAgreementAcceptance.OfCurrentText("en", HostAgreementVia.Offline, "admin");
        HostAgreementLog.Append(this.Save, acceptance);
        Assert.That(HostAgreementLog.Read(this.Save), Is.EqualTo(new[] { acceptance }));
    }

    /// <summary>What can't be written is an error, never a silent success.</summary>
    [Test]
    public void AnUnwritableLogIsAnError()
    {
        var acceptance = HostAgreementAcceptance.OfCurrentText("en", HostAgreementVia.Offline, "admin");
        using (SharedStateFile.Lock(HostAgreementLog.PathIn(this.Save)))
        {
            Assert.Catch<IOException>(() => HostAgreementLog.Append(this.Save, acceptance, TimeSpan.FromMilliseconds(100)));
        }

        Directory.CreateDirectory(HostAgreementLog.PathIn(this.Save));
        Assert.That(() => HostAgreementLog.Append(this.Save, acceptance, TimeSpan.FromMilliseconds(100)), Throws.InstanceOf<IOException>().Or.InstanceOf<UnauthorizedAccessException>());
        Assert.That(HostAgreementLog.FindCurrent(this.Save), Is.Null);
    }

    /// <summary>The backup holds the log; a restore adds what is missing and takes nothing away.</summary>
    [Test]
    public void ABackupKeepsTheLogAndARestoreOnlyAdds()
    {
        HostSettingsStore.Save(Path.Combine(this.Save, HostSettingsStore.FileName), new HostSettings());
        var old = HostAgreementAcceptance.OfCurrentText("vi", HostAgreementVia.Offline, "admin");
        HostAgreementLog.Append(this.Save, old);
        var backup = ControlOperations.CreateBackupZip(this.Save);

        var later = HostAgreementAcceptance.OfCurrentText("en", HostAgreementVia.Update, "second");
        HostAgreementLog.Append(this.Save, later);
        ControlOperations.RestoreBackupZip(this.Save, backup.FileName);
        Assert.That(HostAgreementLog.Read(this.Save), Is.EqualTo(new[] { old, later }));

        File.Delete(HostAgreementLog.PathIn(this.Save));
        ControlOperations.RestoreBackupZip(this.Save, backup.FileName);
        Assert.That(HostAgreementLog.Read(this.Save), Is.EqualTo(new[] { old }));
    }

    /// <summary>An unlinked server sends nothing; a linked one sends each acceptance once, without the account name.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task EachAcceptanceIsSentOnceAsync()
    {
        var acceptance = HostAgreementAcceptance.OfCurrentText("vi", HostAgreementVia.Google, "secret-login");
        HostAgreementLog.Append(this.Save, acceptance);
        var bytes = File.ReadAllBytes(HostAgreementLog.PathIn(this.Save));
        using var hub = new StubHub();
        using var client = new HttpClient(hub);

        Assert.That(DeveloperHub.IsHostAgreementDue(Now, isLinked: true), Is.False, "no sign-in kept");
        Assert.That(await DeveloperHub.SendHostAgreementsAsync(Now, client).ConfigureAwait(false), Is.Zero);
        DeveloperHub.ChangeState(s => s.HostAccountToken = "account-token");
        Assert.That(DeveloperHub.IsHostAgreementDue(Now, isLinked: false), Is.False);
        Assert.That(hub.Bodies, Is.Empty);

        Assert.That(DeveloperHub.IsHostAgreementDue(Now, isLinked: true), Is.True);
        Assert.That(await DeveloperHub.SendHostAgreementsAsync(Now, client).ConfigureAwait(false), Is.EqualTo(1));
        Assert.That(hub.Authorization, Is.EqualTo("Bearer account-token"));
        var body = hub.Bodies.Single();
        Assert.That(body["machine"]!.GetValue<string>(), Is.EqualTo("1234567890abcdef"));
        var sent = body["acceptances"]!.AsArray().Single()!.AsObject();
        Assert.That(sent.Select(p => p.Key), Is.EqualTo(new[] { "id", "acceptedAt", "version", "language", "textHash", "via" }));
        Assert.That(sent["id"]!.GetValue<string>(), Is.EqualTo(acceptance.Id.ToString()));
        Assert.That(body.ToJsonString(), Does.Not.Contain("secret-login"));

        Assert.That(DeveloperHub.IsHostAgreementDue(Now.AddDays(3), isLinked: true), Is.False, "the hub has it");
        Assert.That(DeveloperHub.ReadState().HostAgreementsSentUtc[acceptance.Id.ToString()], Is.EqualTo(Now));
        Assert.That(File.ReadAllBytes(HostAgreementLog.PathIn(this.Save)), Is.EqualTo(bytes), "the log itself isn't rewritten");
    }

    /// <summary>A failure is tried again within the hour, a hub that doesn't know the message once a day.</summary>
    /// <param name="status">The hub's answer.</param>
    /// <param name="notYet">Hours after which it isn't tried again yet.</param>
    /// <param name="again">Hours after which it is.</param>
    /// <returns>The task.</returns>
    [TestCase(503, 0.5, 1)]
    [TestCase(404, 23, 24)]
    [TestCase(401, 5, 6)]
    public async Task AFailureIsTriedAgainLaterAsync(int status, double notYet, double again)
    {
        HostAgreementLog.Append(this.Save, HostAgreementAcceptance.OfCurrentText("en", HostAgreementVia.Offline, "admin"));
        DeveloperHub.ChangeState(s => s.HostAccountToken = "account-token");
        using var hub = new StubHub { Status = status };
        using var client = new HttpClient(hub);

        Assert.That(await DeveloperHub.SendHostAgreementsAsync(Now, client).ConfigureAwait(false), Is.Zero);
        Assert.That(DeveloperHub.IsHostAgreementDue(Now.AddHours(notYet), isLinked: true), Is.False);
        Assert.That(DeveloperHub.IsHostAgreementDue(Now.AddHours(again), isLinked: true), Is.True);
        Assert.That(DeveloperHub.IsAccountSignInNeeded(DeveloperHub.ReadState()), Is.EqualTo(status == 401), "an older hub is no reason to alarm the host");

        hub.Status = 200;
        Assert.That(await DeveloperHub.SendHostAgreementsAsync(Now.AddHours(again), client).ConfigureAwait(false), Is.EqualTo(1));
    }

    /// <summary>At most 20 go in one message, and only what the hub names counts as sent.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AtMostTwentyGoAtOnceAsync()
    {
        for (var i = 0; i < 23; i++)
        {
            HostAgreementLog.Append(this.Save, HostAgreementAcceptance.OfCurrentText("en", HostAgreementVia.Update, "admin"));
        }

        DeveloperHub.ChangeState(s => s.HostAccountToken = "account-token");
        using var hub = new StubHub { Leaves = 1 };
        using var client = new HttpClient(hub);
        Assert.That(await DeveloperHub.SendHostAgreementsAsync(Now, client).ConfigureAwait(false), Is.EqualTo(19));
        hub.Leaves = 0;
        Assert.That(await DeveloperHub.SendHostAgreementsAsync(Now.AddHours(1), client).ConfigureAwait(false), Is.EqualTo(4));
        Assert.That(hub.Bodies.Select(b => b["acceptances"]!.AsArray().Count), Is.EqualTo(new[] { 20, 4 }));
        Assert.That(DeveloperHub.IsHostAgreementDue(Now.AddDays(1), isLinked: true), Is.False);
    }

    private sealed class StubHub : HttpMessageHandler
    {
        public List<JsonObject> Bodies { get; } = [];

        public int Status { get; set; } = 200;

        /// <summary>Gets or sets how many of the acceptances the hub doesn't name as stored.</summary>
        public int Leaves { get; set; }

        public string? Authorization { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.That(request.RequestUri!.ToString(), Is.EqualTo(Hub + "/api/account/host-agreement"));
            this.Authorization = request.Headers.Authorization?.ToString();
            var body = JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken).ConfigureAwait(false))!.AsObject();
            this.Bodies.Add(body);
            var ids = body["acceptances"]!.AsArray().Select(a => a!["id"]!.GetValue<string>()).Skip(this.Leaves);
            var answer = this.Status == 200
                ? new JsonObject { ["ok"] = true, ["stored"] = new JsonArray([.. ids.Select(id => (JsonNode)JsonValue.Create(id)!)]) }
                : new JsonObject();
            return new HttpResponseMessage((HttpStatusCode)this.Status) { Content = new StringContent(answer.ToJsonString()) };
        }
    }
}
