// <copyright file="PacketArchiveTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network.Analyzer.Tests;

using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Text.Json;
using HNMO.Network.Analyzer.Archive;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

/// <summary>Tests for <see cref="PacketArchive"/> and the sessions in it.</summary>
[TestFixture]
internal class PacketArchiveTests
{
    private static readonly DateTime Start = new(2026, 12, 21, 8, 0, 0, DateTimeKind.Utc);

    private readonly Clock _clock = new();
    private NetworkObservationOptions _options = null!;
    private string _folder = null!;

    [SetUp]
    public void SetUp()
    {
        this._folder = Path.Combine(TestContext.CurrentContext.WorkDirectory, "archive-" + Guid.NewGuid());
        this._options = new() { ArchiveEnabled = true, ArchivePath = this._folder };
        this._clock.Now = Start;
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(this._folder))
        {
            Directory.Delete(this._folder, true);
        }
    }

    [TestCase("ARC-01")]
    [TestCase("ARC-02")]
    [TestCase("ARC-03")]
    public async Task ReadAsync(string id)
    {
        var session = this.WriteSession("a/1", ("part-000.mucap", Cases.Input(id).Texts("mucapLines")));
        var loaded = await ArchivedSession.LoadAsync(session).ConfigureAwait(false);
        var expected = Cases.Expected(id);
        Assert.That(loaded.PacketList, Has.Count.EqualTo(expected.GetProperty("loadedPacketCount").GetInt32()));
        if (expected.TryGetProperty("loadedTicks", out _))
        {
            Assert.That(loaded.PacketList.Select(x => x.Timestamp.Ticks), Is.EqualTo(expected.Numbers("loadedTicks")));
            return;
        }

        Assert.That(
            loaded.PacketList.Select(x => (x.Timestamp.Ticks, x.ToServer, x.Size, x.Data)),
            Is.EqualTo(expected.GetProperty("packets").EnumerateArray().Select(x => (x.GetProperty("timestampTicks").GetInt64(), x.GetProperty("toServer").GetBoolean(), x.GetProperty("size").GetInt32(), x.GetProperty("data").GetString()))));
    }

    [TestCase(3, new long[] { 300, 400, 500 })]
    [TestCase(5, new long[] { 100, 200, 300, 400, 500 })]
    [TestCase(0, new long[] { 100, 200, 300, 400, 500 })]
    public async Task ReadOnlyTheNewestAsync(int maximum, long[] ticks)
    {
        var input = Cases.Input("ARC-04");
        Assert.That(input.GetProperty("maximumPacketCount").GetInt32(), Is.EqualTo(3));
        Assert.That(Cases.Expected("ARC-04").Numbers("loadedTicks"), Is.EqualTo(new long[] { 300, 400, 500 }));
        var session = this.WriteSession("a/1", ReadParts(input));
        session.Metadata.Parts.Insert(1, "missing.mucap");
        var loaded = await ArchivedSession.LoadAsync(session, maximumPacketCount: maximum).ConfigureAwait(false);
        Assert.That(loaded.PacketList.Select(x => x.Timestamp.Ticks), Is.EqualTo(ticks));
        Assert.That(loaded.StartTimestamp, Is.EqualTo(Start));
        Assert.That(loaded.Name, Is.EqualTo("a/1"));
    }

    [Test]
    public async Task VersionOfTheClientAsync()
    {
        using var analyzer = new PacketAnalyzer();
        var session = this.WriteSession("a/1", ("part-000.mucap", ["", $"1;True;49;C3 31 F1 01{string.Concat(Enumerable.Repeat(" 00", 45))};1"]));
        Assert.That((await ArchivedSession.LoadAsync(session, analyzer).ConfigureAwait(false)).PacketList.Single().Name, Is.Not.EqualTo("Login075"));
        session.Metadata.ClientVersion = "0.75";
        Assert.That((await ArchivedSession.LoadAsync(session, analyzer).ConfigureAwait(false)).PacketList.Single().Name, Is.EqualTo("Login075"));
    }

    [Test]
    public async Task FirstLineIsNoPacketAsync()
    {
        var session = this.WriteSession("a/1", ("part-000.mucap", ["1;True;3;C1 03 00;1", "2;True;3;C1 03 00;2"]));
        Assert.That((await ArchivedSession.LoadAsync(session).ConfigureAwait(false)).PacketList.Single().Timestamp.Ticks, Is.EqualTo(2));
    }

    [Test]
    public async Task FullQueueAsync()
    {
        var (input, expected) = (Cases.Input("ARC-05"), Cases.Expected("ARC-05"));
        Assert.That(ArchivedSessionWriter.QueueCapacity, Is.EqualTo(input.GetProperty("queueCapacity").GetInt32()));
        Directory.CreateDirectory(this._folder);
        var scheduler = new WaitingScheduler();
        var writer = new ArchivedSessionWriter(this._folder, new() { StartTimestamp = DateTime.UtcNow }, long.MaxValue, scheduler: scheduler);
        for (var i = 0; i < input.GetProperty("enqueuedPacketCount").GetInt32(); i++)
        {
            writer.PacketCaptured([0xC1, 3, 0], false);
        }

        var dropped = expected.GetProperty("droppedPacketCount").GetInt64();
        Assert.That(writer.GetMetadata().DroppedPacketCount, Is.EqualTo(dropped));
        scheduler.Run();
        var written = expected.GetProperty("packetCountWritten").GetInt64();
        await Cases.WaitAsync(() => writer.GetMetadata().PacketCount == written).ConfigureAwait(false);
        writer.PacketCaptured([0xC1, 3, 0], false);
        await writer.CompleteAsync().ConfigureAwait(false);
        var metadata = this.ReadMetadata(this._folder);
        Assert.That((metadata.PacketCount, metadata.DroppedPacketCount), Is.EqualTo((written + 1, dropped)));
        var lines = await File.ReadAllLinesAsync(Path.Combine(this._folder, "part-000.mucap")).ConfigureAwait(false);
        Assert.That(lines[^1], Does.EndWith($";{expected.GetProperty("nextSequenceAfterBurst").GetInt64()}"));
        Assert.That(lines[^2], Does.EndWith($";{written}"));
    }

    [Test]
    public async Task FoldersOfAccountsAsync()
    {
        var archive = this.Create();
        var folders = new List<string>();
        foreach (var name in Cases.Input("ARC-06").Texts("accountNames"))
        {
            var writer = archive.BeginSession(name, 1, null)!;
            folders.Add(writer.GetMetadata().SessionId.Split('/')[0]);
            Assert.That(writer.GetMetadata().AccountName, Is.EqualTo(string.IsNullOrWhiteSpace(name) ? "unknown" : name));
            await writer.CompleteAsync().ConfigureAwait(false);
        }

        Assert.That(folders, Is.EqualTo(Cases.Expected("ARC-06").Texts("sanitizedFolderNames")));
        Assert.That(archive.GetSessions().Select(x => x.Metadata.SessionId), Is.Unique.And.Exactly(5).Items);
        Assert.That(archive.BeginSession("a.b", 1, null)!.GetMetadata().SessionId, Is.EqualTo("a_b/2026-12-21_08-00-00_1"));
        Assert.That(archive.BeginSession("a.b", 1, null)!.GetMetadata().SessionId, Is.EqualTo("a_b/2026-12-21_08-00-00_1-2"));
        Assert.That(archive.BeginSession("a.b", 1, null)!.GetMetadata().SessionId, Is.EqualTo("a_b/2026-12-21_08-00-00_1-3"));
        Assert.That(archive.BeginSession("a\u0001b\u001Fc d", 1, null)!.GetMetadata().SessionId, Does.StartWith("a_b_c d/"));
    }

    [Test]
    public void OnlySessionsInTheArchive()
    {
        var input = Cases.Input("ARC-07");
        this._options.ArchivePath = Path.Combine(this._folder, input.GetProperty("archivePath").GetString()!);
        var archive = this.Create();
        input.Texts("existingValidSessionIds").ForEach(x => this.WriteSession(x));
        var secret = Path.Combine(this._folder, "secrets", "2026-12-21_08-00-00_1");
        var neighbour = Path.Combine(this._folder, "captures-old", "a", "1");
        foreach (var folder in new[] { secret, neighbour })
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "session.json"), "{}");
        }

        Assert.That(input.Texts("sessionIds").Select(x => archive.GetSession(x) is not null), Is.EqualTo(Cases.Expected("ARC-07").GetProperty("resolvedFound").EnumerateArray().Select(x => x.GetBoolean())));
        Assert.That(archive.GetSession(secret), Is.Null);
        Assert.That(archive.GetSession("../captures-old/a/1"), Is.Null);
        if (OperatingSystem.IsLinux())
        {
            var upperCase = Path.Combine(this._folder, "CAPTURES", "a", "1");
            Directory.CreateDirectory(upperCase);
            File.WriteAllText(Path.Combine(upperCase, "session.json"), "{}");
            Assert.That(archive.GetSession("../CAPTURES/a/1"), Is.Null);
        }

        Assert.That(archive.GetSession("a\0b"), Is.Null);
        Assert.That(archive.GetSession(string.Empty), Is.Null);
    }

    [Test]
    public void Housekeeping()
    {
        var (input, expected) = (Cases.Input("ARC-08"), Cases.Expected("ARC-08"));
        this._clock.Now = input.GetProperty("utcNow").GetDateTime();
        this._options.RetentionDays = input.GetProperty("retentionDays").GetInt32();
        this._options.MaximumTotalSizeMb = input.GetProperty("maximumTotalSizeMb").GetInt32();
        foreach (var session in input.GetProperty("sessions").EnumerateArray())
        {
            var start = session.GetProperty("startUtc").GetDateTime();
            var folder = this.WriteSession(session.GetProperty("sessionId").GetString()!, start, session.GetProperty("isRunning").GetBoolean() ? null : start.AddHours(1)).DirectoryPath;
            var rest = session.GetProperty("diskBytes").GetInt64() - new FileInfo(Path.Combine(folder, "session.json")).Length;
            File.WriteAllBytes(Path.Combine(folder, "part-000.mucap"), new byte[rest]);
        }

        this.Create().RunHousekeeping();
        Assert.That(this.Create().GetSessions().Select(x => x.Metadata.SessionId), Is.EquivalentTo(expected.Texts("remainingSessionIds")));
        Assert.That(expected.Texts("emptyAccountDirsRemoved").Select(x => Directory.Exists(Path.Combine(this._folder, x))), Is.All.False);
    }

    [Test]
    public void LimitsOfHousekeeping()
    {
        this.WriteSession("a/1", Start.AddDays(-30), Start);
        this.WriteSession("a/2", Start.AddDays(-30).AddTicks(-1), Start);
        this._options.MaximumTotalSizeMb = 0;
        this._options.RetentionDays = 0;
        this.Create().RunHousekeeping();
        Assert.That(this.Create().GetSessions(), Has.Count.EqualTo(2));
        this._options.RetentionDays = 30;
        this.Create().RunHousekeeping();
        Assert.That(this.Create().GetSessions().Select(x => x.Metadata.SessionId), Is.EqualTo(new[] { "a/1" }));

        // Exactly the limit is still allowed.
        this._options.MaximumTotalSizeMb = 1;
        var folder = Path.Combine(this._folder, "a", "1");
        var rest = 1048576 - new FileInfo(Path.Combine(folder, "session.json")).Length;
        File.WriteAllBytes(Path.Combine(folder, "part-000.mucap"), new byte[rest]);
        this.Create().RunHousekeeping();
        Assert.That(this.Create().GetSessions(), Has.Count.EqualTo(1));
        File.WriteAllBytes(Path.Combine(folder, "part-000.mucap"), new byte[rest + 1]);
        this.Create().RunHousekeeping();
        Assert.That(this.Create().GetSessions(), Is.Empty);
    }

    /// <summary>What was too old doesn't count for the size any more, so the newer sessions stay.</summary>
    [Test]
    public void OldSessionsDoNotCountTwice()
    {
        this._options.RetentionDays = 30;
        this._options.MaximumTotalSizeMb = 1;
        var old = this.WriteSession("a/1", Start.AddDays(-31), Start.AddDays(-31)).DirectoryPath;
        File.WriteAllBytes(Path.Combine(old, "part-000.mucap"), new byte[1048576]);
        this.WriteSession("a/2", Start, Start);
        this.Create().RunHousekeeping();
        Assert.That(this.Create().GetSessions().Select(x => x.Metadata.SessionId), Is.EqualTo(new[] { "a/2" }));
    }

    [Test]
    public async Task DownloadAsync()
    {
        var (input, expected) = (Cases.Input("ARC-09"), Cases.Expected("ARC-09"));
        var session = this.WriteSession("a/1", input.GetProperty("startTimestampUtc").GetDateTime(), null, ReadParts(input));
        session.Metadata.AccountName = input.GetProperty("accountName").GetString()!;
        Assert.That(ArchivedSessionDownload.ContentType, Is.EqualTo(expected.GetProperty("contentType").GetString()));
        Assert.That(ArchivedSessionDownload.GetFileName(session), Is.EqualTo(expected.GetProperty("downloadFileName").GetString()));
        using var target = new MemoryStream();
        await ArchivedSessionDownload.WriteToAsync(session, target).ConfigureAwait(false);
        Assert.That(Encoding.UTF8.GetString(target.ToArray()), Is.EqualTo(string.Concat(expected.Texts("outputLines").Select(x => x + Environment.NewLine))));
    }

    [Test]
    public async Task SessionAsync()
    {
        this._clock.Now = DateTime.UtcNow;
        var archive = this.Create();
        var writer = archive.BeginSession("Hero", 2, new IPEndPoint(IPAddress.Loopback, 5))!;
        var id = $"Hero/{this._clock.Now.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture)}_2";
        Assert.That(this.ReadMetadata(writer.DirectoryPath).EndTimestamp, Is.Null);
        writer.AddCharacterName("One");
        writer.AddCharacterName("Two");
        writer.AddCharacterName("One");
        writer.SetClientVersion(6, 3);
        writer.PacketCaptured([0xC1, 4, 0xAB, 1], false);
        writer.PacketCaptured([0xC1, 3, 0], true);
        await Cases.WaitAsync(() => writer.GetMetadata().PacketCount == 2).ConfigureAwait(false);
        var running = archive.GetSession(id)!;
        for (var i = 0; i < 1000 && (await ArchivedSession.LoadAsync(running).ConfigureAwait(false)).PacketList.Count < 2; i++)
        {
            await Task.Delay(10).ConfigureAwait(false);
        }

        Assert.That((await ArchivedSession.LoadAsync(running).ConfigureAwait(false)).PacketList, Has.Count.EqualTo(2), "The packets of a running session can be read.");
        Assert.That(running.IsRunning);
        Assert.That(running.Metadata.CharacterNames, Is.EqualTo(new[] { "One", "Two" }));
        await writer.CompleteAsync().ConfigureAwait(false);
        await writer.DisposeAsync().ConfigureAwait(false);

        var ended = archive.GetSession(id)!;
        Assert.That(ended.IsRunning, Is.False);
        var metadata = this.ReadMetadata(writer.DirectoryPath);
        Assert.That(metadata.SessionId, Is.EqualTo(id));
        Assert.That((metadata.AccountName, metadata.ServerId, metadata.RemoteEndPoint, metadata.ClientVersion), Is.EqualTo(("Hero", 2, "127.0.0.1:5", "6.3")));
        Assert.That((metadata.PacketCount, metadata.DroppedPacketCount, metadata.TotalBytes), Is.EqualTo((2, 0, 7)));
        Assert.That(metadata.CharacterNames, Is.EqualTo(new[] { "One", "Two" }));
        Assert.That(metadata.Parts, Is.EqualTo(new[] { "part-000.mucap" }));
        Assert.That(metadata.StartTimestamp, Is.EqualTo(this._clock.Now));
        Assert.That(metadata.EndTimestamp, Is.GreaterThanOrEqualTo(this._clock.Now));
        var lines = await File.ReadAllLinesAsync(Path.Combine(writer.DirectoryPath, "part-000.mucap")).ConfigureAwait(false);
        Assert.That(lines[0], Is.EqualTo(this._clock.Now.ToString("O", CultureInfo.InvariantCulture)));
        Assert.That(lines[1], Does.Match("^[0-9]+;True;4;C1 04 AB 01;1$"));
        Assert.That(lines[2], Does.Match("^[0-9]+;False;3;C1 03 00;2$"));
        Assert.That(lines, Has.Length.EqualTo(3));
    }

    [TestCase(0)]
    [TestCase(1)]
    public async Task UsualSizeOfAPartAsync(int megabytes)
    {
        // One of these lines has 0.1 MB, a little more or less.
        this._options.MaximumSessionSizeMb = megabytes;
        var line = "0;True;34952;".Length + (3 * 34952) - 1 + ";100".Length + Environment.NewLine.Length;
        var count = (int)Math.Ceiling((megabytes == 0 ? 50 : 1) * 1048576.0 / line);
        this._clock.Now = DateTime.UtcNow.AddDays(1);
        foreach (var isMore in new[] { false, true })
        {
            var writer = this.Create().BeginSession(isMore ? "more" : "full", 1, null)!;
            for (var i = 0; i < count + (isMore ? 1 : 0); i++)
            {
                writer.PacketCaptured(new byte[34952], false);
            }

            await writer.CompleteAsync().ConfigureAwait(false);
            Assert.That(writer.GetMetadata().Parts, Has.Count.EqualTo(isMore ? 2 : 1));
        }
    }

    [TestCase(0, new[] { 3, 3, 2 })]
    [TestCase(1, new[] { 4, 3 })]
    public async Task NewPartAtTheLimitAsync(int more, int[] expected)
    {
        Directory.CreateDirectory(this._folder);

        // The clock is ahead, so that each line begins with a single zero.
        var line = "0;True;3;C1 03 00;1".Length + Environment.NewLine.Length;
        var writer = new ArchivedSessionWriter(this._folder, new() { StartTimestamp = DateTime.UtcNow.AddDays(1) }, (2 * line) + more);
        for (var i = 0; i < 5; i++)
        {
            writer.PacketCaptured([0xC1, 3, 0], false);
        }

        await writer.CompleteAsync().ConfigureAwait(false);
        var parts = this.ReadMetadata(this._folder).Parts;
        Assert.That(parts, Is.EqualTo(new[] { "part-000.mucap", "part-001.mucap", "part-002.mucap" }.Take(expected.Length)));
        var lines = parts.ConvertAll(x => File.ReadAllLines(Path.Combine(this._folder, x)));
        Assert.That(lines.Select(x => x.Length), Is.EqualTo(expected));
        Assert.That(lines.SelectMany(x => x.Skip(1)), Is.All.StartsWith("0;"));
    }

    [Test]
    public async Task RunningSessionsStayAsync()
    {
        this._options.RetentionDays = 1;
        var archive = this.Create();
        var writer = archive.BeginSession("a", 1, null)!;
        this._clock.Now = Start.AddDays(5);
        this.WriteSession("b/1", Start, Start.AddHours(1));
        archive.RunHousekeeping();
        Assert.That(archive.GetSessions().Select(x => x.Metadata.AccountName), Is.EqualTo(new[] { "a" }));

        // At the end, it's too old, and the end starts the housekeeping.
        await writer.CompleteAsync().ConfigureAwait(false);
        Assert.That(archive.GetSessions(), Is.Empty);
    }

    [Test]
    public async Task InterruptedSessionsAsync()
    {
        var before = this.Create();
        var writer = before.BeginSession("crash", 1, null)!;
        var other = before.BeginSession("other", 2, null)!;
        var archive = this.Create();
        this.WriteLines(writer, ["", "100;True;3;C1 03 00;1", "900;False;4;C1 04 00 01;2", "800;True;3;C1 03 00;3", "5000;True;3;C1 0"], ["", $"{long.MaxValue};True;3;C1 03 00;9"]);
        this.WriteLines(other, ["", "100;True;3;C1 03 00;1"]);
        var running = archive.BeginSession("new", 1, null)!;
        archive.EndInterruptedSessions(3);
        Assert.That(archive.GetSessions().Select(x => x.IsRunning), Is.All.True);

        archive.EndInterruptedSessions(1);
        var ended = this.ReadMetadata(writer.DirectoryPath);
        Assert.That((ended.EndTimestamp, ended.WasInterrupted), Is.EqualTo((Start.AddTicks(900), true)));
        Assert.That((ended.PacketCount, ended.TotalBytes), Is.EqualTo((4, 13)));
        Assert.That((ended.SessionId, ended.AccountName, ended.ServerId), Is.EqualTo((writer.GetMetadata().SessionId, "crash", 1)));
        var untouched = this.ReadMetadata(other.DirectoryPath);
        Assert.That((untouched.EndTimestamp, untouched.WasInterrupted, untouched.PacketCount), Is.EqualTo(((DateTime?)null, false, 0)));
        Assert.That(archive.GetSession(running.GetMetadata().SessionId)!.IsRunning);

        archive.EndInterruptedSessions(2);
        Assert.That(this.ReadMetadata(other.DirectoryPath).EndTimestamp, Is.EqualTo(Start.AddTicks(100)));
        await running.CompleteAsync().ConfigureAwait(false);
        Assert.That((this.ReadMetadata(running.DirectoryPath).WasInterrupted, this.ReadMetadata(running.DirectoryPath).RunId), Is.EqualTo((false, running.GetMetadata().RunId)));
        Assert.That(running.GetMetadata().RunId, Is.Not.Null.And.Not.EqualTo(writer.GetMetadata().RunId));
    }

    [Test]
    public void InterruptedSessionWithoutPackets()
    {
        // Sessions which were written before there were runs count as those of an earlier one. What has ended stays.
        this.WriteSession("a/1", Start.AddDays(-1), null);
        this.WriteSession("b/1", Start.AddDays(-1), Start);
        var archive = this.Create();
        archive.EndInterruptedSessions(0);
        Assert.That(archive.GetSessions().Select(x => (x.Metadata.EndTimestamp, x.Metadata.WasInterrupted)), Is.EquivalentTo(new (DateTime?, bool)[] { (Start.AddDays(-1), true), (Start, false) }));
    }

    [Test]
    public void InterruptedSessionsAreCleanedUp()
    {
        this._options.RetentionDays = 30;
        this.WriteSession("a/1", Start.AddDays(-31), null);
        this.WriteSession("b/1", Start.AddDays(-29), null);
        var archive = this.Create();
        archive.RunHousekeeping();
        Assert.That(archive.GetSessions(), Has.Count.EqualTo(2), "They count as running.");
        this._options.ArchiveEnabled = false;
        archive.EndInterruptedSessions(0);
        Assert.That(archive.GetSessions().Select(x => x.Metadata.SessionId), Is.EqualTo(new[] { "b/1" }));

        this._options.ArchivePath = Path.Combine(this._folder, "missing");
        Assert.DoesNotThrow(() => archive.EndInterruptedSessions(0));
    }

    [Test]
    public async Task WriteErrorAsync()
    {
        this.Create();
        Directory.CreateDirectory(Path.Combine(this._folder, "part-000.mucap"));
        var writer = new ArchivedSessionWriter(this._folder, new() { StartTimestamp = Start }, 100);
        writer.PacketCaptured([0xC1, 3, 0], false);
        await writer.CompleteAsync().ConfigureAwait(false);
        Assert.DoesNotThrow(() => writer.PacketCaptured([0xC1, 3, 0], false));
        Assert.That(this.ReadMetadata(this._folder).EndTimestamp, Is.Not.Null);
    }

    [Test]
    public void NoArchive()
    {
        Assert.That(this.Create().GetSessions(), Is.Empty);
        this._options.ArchiveEnabled = false;
        Assert.That(this.Create().IsEnabled, Is.False);
        Assert.That(this.Create().BeginSession("a", 1, null), Is.Null);
        Assert.That(Directory.Exists(this._folder), Is.False);

        // A file where the folder should be must not stop the player.
        this._options.ArchiveEnabled = true;
        this._options.ArchivePath = typeof(PacketArchiveTests).Assembly.Location;
        Assert.That(this.Create().BeginSession("a", 1, null), Is.Null);
    }

    [Test]
    public void Filter()
    {
        this.WriteSession("alpha/1", Start, Start);
        this.WriteSession("Beta/1", Start.AddDays(1), Start);
        this.WriteSession("gamma/1", Start.AddDays(-1), Start);
        File.WriteAllText(Path.Combine(this.WriteSession("broken/1").DirectoryPath, "session.json"), "{");
        var archive = this.Create();
        Assert.That(archive.GetSessions().Select(x => x.Metadata.AccountName), Is.EqualTo(new[] { "Beta", "alpha", "gamma" }));
        Assert.That(archive.GetSessions("bet").Select(x => x.Metadata.AccountName), Is.EqualTo(new[] { "Beta" }));
        Assert.That(archive.GetSessions(" "), Has.Count.EqualTo(3));
    }

    [Test]
    public void Settings()
    {
        var options = new NetworkObservationOptions();
        Assert.That(NetworkObservationOptions.SectionName, Is.EqualTo("NetworkObservation"));
        Assert.That((options.ArchiveEnabled, options.ArchivePath, options.MaximumSessionSizeMb, options.MaximumTotalSizeMb, options.RetentionDays), Is.EqualTo((false, "captures", 50, 1000, 30)));
    }

    [Test]
    public async Task LoadDefaultsAndCancellationAsync()
    {
        var archive = this.Create();
        var writer = archive.BeginSession("acc", 1, null)!;
        writer.PacketCaptured([0xC1, 3, 0], true);
        writer.PacketCaptured([0xC1, 4, 0, 1], false);
        await writer.CompleteAsync().ConfigureAwait(false);
        var session = archive.GetSession(writer.GetMetadata().SessionId)!;

        var loaded = await ArchivedSession.LoadAsync(session).ConfigureAwait(false);
        Assert.That(loaded.PacketList.Select(x => x.Data), Is.EqualTo(new[] { "C1 03 00", "C1 04 00 01" }));

        using var cts = new System.Threading.CancellationTokenSource();
        await cts.CancelAsync().ConfigureAwait(false);
        Assert.CatchAsync<OperationCanceledException>(() => ArchivedSession.LoadAsync(session, cancellationToken: cts.Token));
    }

    private static (string Name, List<string> Lines)[] ReadParts(JsonElement input)
        => [.. input.GetProperty("parts").EnumerateObject().Select(x => (x.Name, x.Value.EnumerateArray().Select(y => y.GetString()!).ToList()))];

    private PacketArchive Create() => new(Options.Create(this._options), NullLogger<PacketArchive>.Instance, this._clock);

    private ArchivedSessionMetadata ReadMetadata(string folder) => JsonSerializer.Deserialize<ArchivedSessionMetadata>(File.ReadAllText(Path.Combine(folder, "session.json")))!;

    /// <summary>Writes what a crashed server leaves. Its writer doesn't touch the files, because it gets no packets.</summary>
    private void WriteLines(ArchivedSessionWriter writer, params string[][] parts)
    {
        var metadata = this.ReadMetadata(writer.DirectoryPath);
        foreach (var (index, lines) in parts.Index())
        {
            metadata.Parts.Add($"part-{index:D3}.mucap");
            File.WriteAllLines(Path.Combine(writer.DirectoryPath, metadata.Parts[^1]), lines);
        }

        File.WriteAllText(Path.Combine(writer.DirectoryPath, "session.json"), JsonSerializer.Serialize(metadata));
    }

    private ArchivedSessionInfo WriteSession(string id, params (string Name, List<string> Lines)[] parts) => this.WriteSession(id, Start, null, parts);

    private ArchivedSessionInfo WriteSession(string id, DateTime start, DateTime? end, params (string Name, List<string> Lines)[] parts)
    {
        var folder = Path.Combine(this._options.ArchivePath, id);
        Directory.CreateDirectory(folder);
        var metadata = new ArchivedSessionMetadata { SessionId = id, AccountName = id.Split('/')[0], StartTimestamp = start, EndTimestamp = end, Parts = [.. parts.Select(x => x.Name)] };
        File.WriteAllText(Path.Combine(folder, "session.json"), JsonSerializer.Serialize(metadata));
        foreach (var (name, lines) in parts)
        {
            File.WriteAllLines(Path.Combine(folder, name), lines);
        }

        return new(folder, metadata);
    }

    private sealed class Clock : TimeProvider
    {
        public DateTime Now { get; set; }

        public override DateTimeOffset GetUtcNow() => new(this.Now, TimeSpan.Zero);
    }

    private sealed class WaitingScheduler : TaskScheduler
    {
        private readonly List<Task> _tasks = [];

        public void Run() => this._tasks.ForEach(x => this.TryExecuteTask(x));

        protected override IEnumerable<Task> GetScheduledTasks() => this._tasks;

        protected override void QueueTask(Task task) => this._tasks.Add(task);

        protected override bool TryExecuteTaskInline(Task task, bool taskWasPreviouslyQueued) => false;
    }
}
