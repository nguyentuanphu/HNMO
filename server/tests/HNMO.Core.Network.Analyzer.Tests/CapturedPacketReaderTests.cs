// <copyright file="CapturedPacketReaderTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network.Analyzer.Tests;

/// <summary>Tests for <see cref="CapturedPacketReader"/>.</summary>
[TestFixture]
internal class CapturedPacketReaderTests
{
    private readonly List<string> _packets = [];
    private int _completed;

    [SetUp]
    public void SetUp()
    {
        this._packets.Clear();
        this._completed = 0;
    }

    [TestCase("CAP-01")]
    [TestCase("CAP-02")]
    [TestCase("CAP-03")]
    [TestCase("CAP-04")]
    public async Task ExamplesAsync(string id)
    {
        var reader = this.CreateReader();
        var expected = Cases.Expected(id);
        var perWrite = expected.TryGetProperty("emittedFramesPerWrite", out _) ? expected.Numbers("emittedFramesPerWrite") : null;
        var isCompleted = expected.GetProperty("completedInvoked").GetBoolean();
        long count = 0;
        foreach (var (index, write) in Cases.Input(id).Texts("writesHex").Index())
        {
            await reader.Write(write.TryParseArray()).ConfigureAwait(false);
            if (perWrite is not null)
            {
                await Task.Delay(50).ConfigureAwait(false);
                count += perWrite[index];
                await Cases.WaitAsync(() => this._packets.Count == count).ConfigureAwait(false);
            }
            else if (isCompleted)
            {
                await Cases.WaitAsync(() => this._completed > 0).ConfigureAwait(false);
            }
        }

        var frames = expected.Texts("emittedFramesHex");
        await Cases.WaitAsync(() => this._packets.Count == frames.Count).ConfigureAwait(false);
        await Task.Delay(50).ConfigureAwait(false);
        Assert.That(this._packets, Is.EqualTo(frames));
        Assert.That(this._completed, Is.EqualTo(isCompleted ? 1 : 0));
    }

    [Test]
    public async Task NothingAfterAMistakeAsync()
    {
        var reader = this.CreateReader();
        await reader.Write([0xC1, 4, 0, 1, 0xFF, 1, 2]).ConfigureAwait(false);
        await Cases.WaitAsync(() => this._completed == 1).ConfigureAwait(false);
        Assert.That((await reader.Write([0xC1, 4, 0, 2]).ConfigureAwait(false)).IsCompleted);
        await reader.CompleteAsync().ConfigureAwait(false);
        await Task.Delay(50).ConfigureAwait(false);
        Assert.That(this._packets, Is.EqualTo(new[] { "C1 04 00 01" }));
        Assert.That(this._completed, Is.EqualTo(1));
    }

    [Test]
    public async Task LargestPacketAsync()
    {
        var reader = this.CreateReader();
        var packet = new byte[ushort.MaxValue];
        (packet[0], packet[1], packet[2], packet[^1]) = (0xC2, 0xFF, 0xFF, 0xAB);
        await reader.Write(packet).ConfigureAwait(false);
        await Cases.WaitAsync(() => this._packets.Count == 1).ConfigureAwait(false);
        Assert.That(this._packets[0].TryParseArray(), Is.EqualTo(packet));
    }

    [Test]
    public async Task EndAsync([Values] bool withError)
    {
        var reader = this.CreateReader();
        await reader.Write([0xC1, 4, 0, 1, 0xC1, 4]).ConfigureAwait(false);
        await reader.CompleteAsync(withError ? new InvalidOperationException() : null).ConfigureAwait(false);
        await reader.CompleteAsync().ConfigureAwait(false);
        await Cases.WaitAsync(() => this._completed == 1).ConfigureAwait(false);
        await Task.Delay(50).ConfigureAwait(false);
        Assert.That(this._completed, Is.EqualTo(1));
    }

    private CapturedPacketReader CreateReader() => new(x => this._packets.Add(new Packet(default, x.ToArray(), false).Data), () => Interlocked.Increment(ref this._completed));
}
