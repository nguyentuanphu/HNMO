// <copyright file="LauncherLayoutAndRefreshTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#pragma warning disable CA1416
namespace HNMO.ClientLauncher.Tests;

using System.Drawing;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Runtime.Versioning;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using NUnit.Framework;

/// <summary>
/// Regression tests verifying responsive DPI layout at 100/125/150%, non-empty Play button painting,
/// responsive News modal layout, and stale-safe <c>launcher-info</c> refresh on <see cref="MainForm.SelectServer"/>.
/// </summary>
[TestFixture]
[SupportedOSPlatform("windows")]
[Apartment(ApartmentState.STA)]
public sealed class LauncherLayoutAndRefreshTests
{
    [TestCase(980, 712, 1.00F)]
    [TestCase(980, 712, 1.25F)]
    [TestCase(980, 712, 1.50F)]
    [TestCase(760, 560, 1.00F)]
    [TestCase(760, 560, 1.50F)]
    public void MainForm_RightServersColumnAndPlayButton_FitWithoutClippingAtDpiScales(int baseWidth, int baseHeight, float scale)
    {
        var server = CreateSampleServer("srv-dpi", "HenryN Mu Online", "online", "1.0.8");
        using var http = new HttpClient(new AsyncStubHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound))));
        using var form = new MainForm(null, http)
        {
            ShowInTaskbar = false,
            StartPosition = FormStartPosition.Manual,
            Location = new Point(-32000, -32000),
            SuppressMessageBoxesForTests = true,
            SkipCatalogSaveForTests = true,
        };
        form.SetTestServers(new[] { server });
        form.Show();
        try
        {
            if (scale > 1.01F)
            {
                form.Scale(new SizeF(scale, scale));
            }

            form.Size = new Size(
                (int)Math.Round(baseWidth * scale),
                (int)Math.Round(baseHeight * scale));
            form.PerformLayout();
            Application.DoEvents();

            var bodyHost = GetPrivateField<Panel>(form, "_bodyScrollHost");
            var playCard = GetPrivateField<Panel>(form, "_playBoxCard");
            var menuBtn = GetPrivateField<Button>(form, "_serverMenuButton");
            var cardsPanel = GetPrivateField<FlowLayoutPanel>(form, "_serverCardsPanel");
            var chipsPanel = GetPrivateField<FlowLayoutPanel>(form, "_realmChipsPanel");
            var playBtn = GetPrivateField<Button>(form, "_playButton");
            var secTable = GetPrivateField<TableLayoutPanel>(form, "_secondaryWebTable");
            var signInBtn = GetPrivateField<Button>(form, "_signInWebsiteButton");

            var cardInForm = ToAncestorClientRect(playCard, form);
            var menuInForm = ToAncestorClientRect(menuBtn, form);
            var playInForm = ToAncestorClientRect(playBtn, form);
            var secInForm = ToAncestorClientRect(secTable, form);

            Assert.Multiple(() =>
            {
                Assert.That(bodyHost.HorizontalScroll.Visible, Is.False, $"Horizontal scrollbar appeared at {baseWidth}x{baseHeight} ({scale:P0})");
                Assert.That(cardsPanel.HorizontalScroll.Visible, Is.False, $"Server cards horizontal scrollbar appeared at {baseWidth}x{baseHeight} ({scale:P0})");
                Assert.That(cardInForm.Right, Is.LessThanOrEqualTo(form.ClientSize.Width), $"_playBoxCard clipped horizontally: {cardInForm} vs {form.ClientSize}");
                Assert.That(menuInForm.Right, Is.LessThanOrEqualTo(cardInForm.Right), "_serverMenuButton clipped inside _playBoxCard");
                Assert.That(menuInForm.Right, Is.LessThanOrEqualTo(form.ClientSize.Width), "_serverMenuButton clipped outside form");
                Assert.That(playBtn.Visible, Is.True);
                Assert.That(playBtn.Text, Is.Not.Empty);
                Assert.That(playInForm.Left, Is.GreaterThanOrEqualTo(cardInForm.Left));
                Assert.That(playInForm.Right, Is.LessThanOrEqualTo(cardInForm.Right), "_playButton clipped inside _playBoxCard");
                Assert.That(playInForm.Right, Is.LessThanOrEqualTo(form.ClientSize.Width), "_playButton clipped outside form");
                Assert.That(playBtn.Width, Is.GreaterThanOrEqualTo(280));
                Assert.That(playBtn.Height, Is.GreaterThanOrEqualTo(44));
                Assert.That(secInForm.Right, Is.LessThanOrEqualTo(cardInForm.Right), "_secondaryWebTable clipped inside _playBoxCard");
                Assert.That(secInForm.Right, Is.LessThanOrEqualTo(form.ClientSize.Width), "_secondaryWebTable clipped outside form");
                Assert.That(signInBtn.Width, Is.GreaterThanOrEqualTo(140));
            });

            if (baseHeight >= 712)
            {
                Assert.That(cardInForm.Bottom, Is.LessThanOrEqualTo(form.ClientSize.Height), $"_playBoxCard clipped vertically at {baseWidth}x{baseHeight} ({scale:P0})");
                Assert.That(playInForm.Bottom, Is.LessThanOrEqualTo(form.ClientSize.Height), "_playButton clipped below fold");
                Assert.That(secInForm.Bottom, Is.LessThanOrEqualTo(form.ClientSize.Height), "_secondaryWebTable clipped below fold");
            }

            // Every wrapped realm chip must fit vertically inside _realmChipsPanel with zero clipping.
            var chips = chipsPanel.Controls.OfType<Button>().ToArray();
            Assert.That(chips.Length, Is.EqualTo(3));
            foreach (var chip in chips)
            {
                Assert.That(chip.Bottom, Is.LessThanOrEqualTo(chipsPanel.ClientSize.Height + 1), $"Realm chip '{chip.Text}' clipped vertically ({chip.Bounds} vs {chipsPanel.ClientSize})");
                Assert.That(chip.Right, Is.LessThanOrEqualTo(chipsPanel.ClientSize.Width + 1), $"Realm chip '{chip.Text}' clipped horizontally ({chip.Bounds} vs {chipsPanel.ClientSize})");
            }

            // Verify enabled gold Play button actually paints visible dark ink text (not an empty yellow box).
            using (var btnBmp = new Bitmap(playBtn.Width, playBtn.Height))
            {
                playBtn.DrawToBitmap(btnBmp, new Rectangle(0, 0, btnBmp.Width, btnBmp.Height));
                var goldPixels = 0;
                var darkInkPixels = 0;
                for (var y = 2; y < btnBmp.Height - 2; y += 2)
                {
                    for (var x = 2; x < btnBmp.Width - 2; x += 2)
                    {
                        var p = btnBmp.GetPixel(x, y);
                        if (p.R > 210 && p.G > 170 && p.B < 160)
                        {
                            goldPixels++;
                        }
                        else if (p.R < 80 && p.G < 80 && p.B < 80)
                        {
                            darkInkPixels++;
                        }
                    }
                }

                Assert.That(goldPixels, Is.GreaterThan(100), "Play button must paint gold background.");
                Assert.That(darkInkPixels, Is.GreaterThan(15), "Play button must paint visible text pixels (never empty yellow button).");
            }

            // Verify News modal stretches cards to container width with zero horizontal overflow.
            using var newsModal = form.CreateNewsModal(server);
            newsModal.ShowInTaskbar = false;
            newsModal.StartPosition = FormStartPosition.Manual;
            newsModal.Location = new Point(-32000, -32000);
            newsModal.Show();
            if (scale > 1.01F)
            {
                newsModal.Scale(new SizeF(scale, scale));
            }

            newsModal.PerformLayout();
            Application.DoEvents();
            var newsScroll = newsModal.Controls.OfType<Panel>().Single();
            var newsStack = newsScroll.Controls.OfType<TableLayoutPanel>().Single();
            Assert.That(newsStack.Width, Is.EqualTo(newsScroll.ClientSize.Width));
            foreach (Control card in newsStack.Controls)
            {
                Assert.That(card.Right, Is.LessThanOrEqualTo(newsStack.ClientSize.Width), $"News modal card clipped: {card.Bounds} vs {newsStack.ClientSize}");
            }

            newsModal.Close();
        }
        finally
        {
            form.Close();
        }
    }

    [Test]
    public async Task SelectServer_RefreshesStaleVersionFromLauncherInfo_AndIgnoresLateResponseAsync()
    {
        var slowGateA = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var returnSlowA = false;
        var hitsA = 0;
        var hitsB = 0;

        using var http = new HttpClient(new AsyncStubHandler(async req =>
        {
            var host = req.RequestUri!.Host;
            if (host == "srv-a.test")
            {
                Interlocked.Increment(ref hitsA);
                if (returnSlowA)
                {
                    return await slowGateA.Task.ConfigureAwait(false);
                }

                return JsonResponse("""{"serverId":"srv-a","name":"Server A","status":"online","connectPort":1,"playersOnline":7,"version":"1.0.8"}""");
            }

            if (host == "srv-b.test")
            {
                Interlocked.Increment(ref hitsB);
                return JsonResponse("""{"serverId":"srv-b","name":"Server B","status":"online","connectPort":1,"playersOnline":19,"version":"1.0.9"}""");
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }));

        var serverA = new SavedServerEntry
        {
            ServerId = "srv-a",
            Name = "Server A",
            Host = "127.0.0.1",
            Port = 1,
            WebsiteUrl = "http://srv-a.test",
            Status = "online",
            ServerVersion = "1.0.6",
        };
        var serverB = new SavedServerEntry
        {
            ServerId = "srv-b",
            Name = "Server B",
            Host = "127.0.0.1",
            Port = 1,
            WebsiteUrl = "http://srv-b.test",
            Status = "online",
            ServerVersion = "1.0.6",
        };

        using var form = new MainForm(null, http)
        {
            ShowInTaskbar = false,
            StartPosition = FormStartPosition.Manual,
            Location = new Point(-32000, -32000),
            SkipCatalogSaveForTests = true,
        };
        form.SetServersForTest(new[] { serverA, serverB }, selectedIndex: 0);
        form.CreateControl();

        var metaLabel = GetPrivateField<Label>(form, "_serverMetaLabel");
        var cardsPanel = GetPrivateField<FlowLayoutPanel>(form, "_serverCardsPanel");

        Assert.That(metaLabel.Text, Does.Contain("v1.0.6"));

        // 1. Selecting server A refreshes launcher-info and replaces stale "1.0.6" with live "1.0.8".
        form.SelectServer(serverA, refreshDetails: true);
        await PumpUntilAsync(() => Volatile.Read(ref hitsA) >= 1 && serverA.ServerVersion == "1.0.8", TimeSpan.FromSeconds(5)).ConfigureAwait(true);

        Assert.Multiple(() =>
        {
            Assert.That(serverA.ServerVersion, Is.EqualTo("1.0.8"));
            Assert.That(metaLabel.Text, Does.Contain("v1.0.8"));
            Assert.That(metaLabel.Text, Does.Not.Contain("v1.0.6"));
            Assert.That(FindLabels(cardsPanel).Any(l => l.Text == "1.0.8"), Is.True, "Server card version badge must refresh to 1.0.8.");
        });

        // 2. Race guard: slow response for server A ("1.0.5") returning after switching to server B ("1.0.9") must NOT overwrite UI or server A.
        returnSlowA = true;
        serverA.ServerVersion = "1.0.6";
        form.SelectServer(serverA, refreshDetails: true);
        form.SelectServer(serverB, refreshDetails: true);

        await PumpUntilAsync(() => Volatile.Read(ref hitsB) >= 1 && serverB.ServerVersion == "1.0.9", TimeSpan.FromSeconds(5)).ConfigureAwait(true);
        Assert.That(form.SelectedServer, Is.SameAs(serverB));
        Assert.That(metaLabel.Text, Does.Contain("v1.0.9"));

        slowGateA.SetResult(JsonResponse("""{"serverId":"srv-a","name":"Server A","status":"online","connectPort":1,"playersOnline":1,"version":"1.0.5"}"""));
        await Task.Delay(150).ConfigureAwait(true);
        Application.DoEvents();

        Assert.Multiple(() =>
        {
            Assert.That(form.SelectedServer, Is.SameAs(serverB));
            Assert.That(metaLabel.Text, Does.Contain("v1.0.9"));
            Assert.That(metaLabel.Text, Does.Not.Contain("v1.0.5"));
            Assert.That(serverA.ServerVersion, Is.EqualTo("1.0.6"), "Stale response from cancelled selection must not mutate serverA.");
        });
    }

    private static async Task PumpUntilAsync(Func<bool> predicate, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (!predicate() && DateTime.UtcNow < deadline)
        {
            Application.DoEvents();
            await Task.Delay(15).ConfigureAwait(true);
        }

        Application.DoEvents();
    }

    private static SavedServerEntry CreateSampleServer(string id, string name, string status, string version) =>
        new()
        {
            ServerId = id,
            Name = name,
            Host = "127.0.0.1",
            Port = 1,
            WebsiteUrl = "http://sample.test",
            Status = status,
            PlayersOnline = 12,
            PingMs = 4,
            ServerVersion = version,
            SelectedSeason = "s6",
            LastPlayedUtc = DateTimeOffset.UtcNow.AddHours(-1),
            LastPlayedSeason = "s6",
            Description = "MU Online Season 6.3, Season 9 & Classic 0.97d",
            Seasons =
            [
                new ServerSeasonOption { Id = "s6", Name = "Season 6.3", Badge = "S6.3", Port = 44406, Online = true },
                new ServerSeasonOption { Id = "s9", Name = "Season 9", Badge = "S9", Port = 44506, Online = true },
                new ServerSeasonOption { Id = "classic", Name = "Classic 0.97d", Badge = "0.97d", Port = 44706, Online = true },
            ],
            Notices =
            [
                new ServerNoticeItem
                {
                    Kind = "Event",
                    KindVi = "Sự kiện",
                    Title = "Weekend Castle Siege & Double EXP Event",
                    TitleVi = "Sự kiện Công Thành Chiến & x2 EXP cuối tuần",
                    Summary = "Join your guild this Saturday at 20:00 server time for bonus rewards and rare drops across Lorencia and Valley of Loren.",
                    SummaryVi = "Tham gia cùng bang hội vào tối thứ Bảy lúc 20:00 để nhận thưởng gấp đôi và nhiều vật phẩm hiếm.",
                    PublishedAt = "2026-12-20T09:00:00Z",
                },
            ],
        };

    private static Rectangle ToAncestorClientRect(Control control, Control ancestor)
    {
        var topLeftScreen = control.Parent!.PointToScreen(control.Location);
        var topLeftAncestor = ancestor.PointToClient(topLeftScreen);
        return new Rectangle(topLeftAncestor, control.Size);
    }

    private static T GetPrivateField<T>(object instance, string fieldName) where T : class =>
        (T)instance.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(instance)!;

    private static IEnumerable<Label> FindLabels(Control root)
    {
        foreach (Control child in root.Controls)
        {
            if (child is Label lbl)
            {
                yield return lbl;
            }

            foreach (var nested in FindLabels(child))
            {
                yield return nested;
            }
        }
    }

    private static HttpResponseMessage JsonResponse(string json) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };

    private sealed class AsyncStubHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            responder(request);
    }
}
#pragma warning restore CA1416
