// <copyright file="PublicItemTrailFaultsTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Diagnostics;
using System.IO;
using HNMO.GameLogic.ItemTrail;

/// <summary>Tests what <see cref="PublicItemTrailWriter"/> does when the disk fails, the server stops, or the files are full.</summary>
[TestFixture]
public sealed class PublicItemTrailFaultsTest
{
    private string _directory = null!;

    /// <summary>Creates the directory.</summary>
    [SetUp]
    public void SetUp() => this._directory = Directory.CreateTempSubdirectory("hnmo-item-trail").FullName;

    /// <summary>Deletes the directory.</summary>
    [TearDown]
    public void TearDown() => Directory.Delete(this._directory, true);

    /// <summary>After a failed write, the next events are written again.</summary>
    [Test]
    public async Task GoesOnAfterAFailedWriteAsync()
    {
        await using var writer = this.CreateWriter();
        var file = Path.Combine(this._directory, "s6", $"{DateTime.UtcNow:yyyy-MM-dd}.jsonl");
        Directory.CreateDirectory(file);
        Assert.That(writer.TryEnqueue(CreateInput("First")), Is.True);
        await writer.FlushAsync().WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);

        Directory.Delete(file);
        Assert.That(writer.TryEnqueue(CreateInput("Second")), Is.True);
        await writer.FlushAsync().WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        Assert.That(await File.ReadAllTextAsync(file).ConfigureAwait(false), Does.Contain("Second"));
    }

    /// <summary>What is still in the queue when the server stops, is written.</summary>
    [Test]
    public async Task WritesTheQueueWhenTheServerStopsAsync()
    {
        var writer = this.CreateWriter();
        for (var i = 0; i < 500; i++)
        {
            Assert.That(writer.TryEnqueue(CreateInput("Sword " + i)), Is.True);
        }

        await writer.DisposeAsync().ConfigureAwait(false);
        Assert.That(File.ReadLines(Directory.GetFiles(this._directory, "*.jsonl", SearchOption.AllDirectories).Single()).Count(), Is.EqualTo(500));
    }

    /// <summary>Measures one search in full files (20,000 entries a day).</summary>
    /// <param name="days">The number of days.</param>
    [Explicit]
    [TestCase(7)]
    [TestCase(30)]
    public async Task CostOfASearchAsync(int days)
    {
        await using var writer = this.CreateWriter(days);
        writer.TryEnqueue(CreateInput("Sword of Destruction"));
        await writer.FlushAsync().ConfigureAwait(false);
        var today = Directory.GetFiles(this._directory, "*.jsonl", SearchOption.AllDirectories).Single();
        var text = string.Concat(Enumerable.Repeat(await File.ReadAllTextAsync(today).ConfigureAwait(false), PublicItemTrailWriter.MaxEntriesPerDay));
        for (var i = 0; i < days; i++)
        {
            await File.WriteAllTextAsync(Path.Combine(Path.GetDirectoryName(today)!, $"{DateTime.UtcNow.AddDays(-i):yyyy-MM-dd}.jsonl"), text).ConfigureAwait(false);
        }

        writer.Query(new PublicItemTrailQuery { RealmKey = "s6", FromDate = DateOnly.FromDateTime(DateTime.UtcNow), Limit = 25 });
        var allocated = GC.GetTotalAllocatedBytes(true);
        var watch = Stopwatch.StartNew();
        var result = writer.Query(new PublicItemTrailQuery { RealmKey = "s6", ItemQuery = "destruction", Limit = 25 });
        TestContext.Out.WriteLine($"{days} days, {text.Length * (long)days / 1_000_000} MB: {watch.ElapsedMilliseconds} ms, {(GC.GetTotalAllocatedBytes(true) - allocated) / 1_000_000} MB allocated, {result.Total} found, working set {Environment.WorkingSet / 1_000_000} MB");
        Assert.That(result.Total, Is.EqualTo(days * PublicItemTrailWriter.MaxEntriesPerDay));
    }

    private static PublicItemTrailRecordInput CreateInput(string name) => new() { RealmKey = "s6", EventType = "box", CharacterName = "Target", ItemNameEn = name, ItemNameVi = name, SourceLabel = "Box" };

    private PublicItemTrailWriter CreateWriter(int days = 7)
    {
        var writer = new PublicItemTrailWriter(this._directory, isHubEnabled: () => true);
        writer.SetSeasonConfig("s6", new PublicItemTrailSeasonConfig { Enabled = true, RetentionDays = days });
        return writer;
    }
}
