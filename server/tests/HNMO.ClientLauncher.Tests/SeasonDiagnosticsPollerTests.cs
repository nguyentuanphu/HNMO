// <copyright file="SeasonDiagnosticsPollerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using HNMO.Tray;
using NUnit.Framework;

namespace HNMO.ClientLauncher.Tests;

[TestFixture]
public sealed class SeasonDiagnosticsPollerTests
{
    private const string FullAnswer = """
        {"realm":"s6","running":true,"measured":{"realm":"s6","players":3,"offlinePlayers":1,"bots":20,"activeMaps":5,"cpuPercent":4.2,"ramMb":742}}
        """;

    [Test]
    public async Task ClosedPanelsAskNothingAsync()
    {
        var calls = new List<string>();
        var poller = new SeasonDiagnosticsPoller((realm, _) =>
        {
            calls.Add(realm);
            return Task.FromResult<SeasonDiagnosticsSnapshot?>(null);
        });

        await poller.PollExpandedOnceAsync("en");
        Assert.That(calls, Is.Empty);

        poller.SetExpanded("s6", true);
        await poller.PollExpandedOnceAsync("en");
        poller.SetExpanded("s6", false);
        await poller.PollExpandedOnceAsync("en");
        Assert.That(calls, Is.EqualTo(new[] { "s6" }));
        Assert.That(poller.GetDisplayText("s6"), Is.Null, "old figures must not come back when the panel is opened again");
    }

    [Test]
    public async Task ASlowAnswerIsNotAskedForTwiceAsync()
    {
        var answer = new TaskCompletionSource<SeasonDiagnosticsSnapshot?>();
        var calls = 0;
        var poller = new SeasonDiagnosticsPoller((_, _) =>
        {
            calls++;
            return answer.Task;
        });
        poller.SetExpanded("s6", true);

        var first = poller.PollExpandedOnceAsync("en");
        await poller.PollExpandedOnceAsync("en");
        Assert.That(calls, Is.EqualTo(1));

        answer.SetResult(new SeasonDiagnosticsSnapshot(false, null));
        Assert.That((await first)["s6"], Is.EqualTo("Stopped."));
    }

    [Test]
    public void ShowsTheMeasuredFiguresInBothLanguages()
    {
        using var doc = JsonDocument.Parse(FullAnswer);
        var snapshot = SeasonDiagnosticsPoller.ParseSnapshot(doc.RootElement);

        Assert.That(SeasonDiagnosticsPoller.Format(snapshot, "en"), Is.EqualTo(
            "Running · 3 players · 1 playing offline · 20 bots · 5 maps with characters" + Environment.NewLine
            + "This season's server program: CPU 4.2% of this computer · RAM 742 MB"));
        Assert.That(SeasonDiagnosticsPoller.Format(snapshot, "vi"), Is.EqualTo(
            "Đang chạy · 3 người chơi · 1 chơi ngoại tuyến · 20 bot · 5 bản đồ có nhân vật" + Environment.NewLine
            + "Chương trình server của season này: CPU 4.2% của máy này · RAM 742 MB"));
    }

    [TestCase("""{"running":true,"measured":null}""", "Running, no figures yet.")]
    [TestCase("""{"running":true,"measured":{"players":3}}""", "Running, no figures yet.")]
    [TestCase("""{"running":false,"measured":null}""", "Stopped.")]
    [TestCase("""{"error":"x"}""", "No figures: HNMO doesn't answer yet.")]
    public void AnUnknownFigureIsNeverShownAsZero(string answer, string expected)
    {
        using var doc = JsonDocument.Parse(answer);
        Assert.That(SeasonDiagnosticsPoller.Format(SeasonDiagnosticsPoller.ParseSnapshot(doc.RootElement), "en"), Is.EqualTo(expected));
    }

    [Test]
    public async Task AFailedCallShowsThatHnmoDoesNotAnswerAsync()
    {
        var poller = new SeasonDiagnosticsPoller((_, _) => throw new HttpRequestException("refused"));
        poller.SetExpanded("s9", true);
        Assert.That((await poller.PollExpandedOnceAsync("vi"))["s9"], Is.EqualTo("Chưa có số liệu: HNMO chưa trả lời."));
    }

    [Test]
    public void ShowsBusyTimeAndNetworkCostInBothLanguages()
    {
        const string answer = """
            {"realm":"s6","running":true,"measured":{"realm":"s6","players":3,"offlinePlayers":1,"bots":20,"activeMaps":5,"cpuPercent":4.2,"ramMb":742,"bytesInPerSec":2048,"bytesOutPerSec":1048576,"botMsPerSec":12.3,"monsterMsPerSec":45.6,"playerMsPerSec":7.8,"dbSaveMsPerSec":9.1}}
            """;
        using var doc = JsonDocument.Parse(answer);
        var snapshot = SeasonDiagnosticsPoller.ParseSnapshot(doc.RootElement);

        Assert.That(SeasonDiagnosticsPoller.Format(snapshot, "en"), Is.EqualTo(
            "Running · 3 players · 1 playing offline · 20 bots · 5 maps with characters" + Environment.NewLine
            + "This season's server program: CPU 4.2% of this computer · RAM 742 MB" + Environment.NewLine
            + "Busy time per second: Bots 12.3 ms · Monsters 45.6 ms · Saving 9.1 ms · Network 2.0 KB/s in / 1.0 MB/s out"));
        Assert.That(SeasonDiagnosticsPoller.Format(snapshot, "vi"), Is.EqualTo(
            "Đang chạy · 3 người chơi · 1 chơi ngoại tuyến · 20 bot · 5 bản đồ có nhân vật" + Environment.NewLine
            + "Chương trình server của season này: CPU 4.2% của máy này · RAM 742 MB" + Environment.NewLine
            + "Thời gian bận mỗi giây: Bot 12.3 ms · Quái 45.6 ms · Lưu 9.1 ms · Mạng 2.0 KB/s vào / 1.0 MB/s ra"));
    }
}
