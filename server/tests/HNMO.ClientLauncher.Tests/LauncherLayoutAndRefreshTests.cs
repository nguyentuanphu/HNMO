// <copyright file="LauncherLayoutAndRefreshTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#pragma warning disable CA1416
namespace HNMO.ClientLauncher.Tests;

using System.Drawing;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using NUnit.Framework;

/// <summary>
/// Regression tests verifying responsive DPI layout at 100/125/150/200% (EN + VI), non-empty Play button painting,
/// responsive modals, stale-safe <c>launcher-info</c> refresh, join/resume races, SemVer normalization,
/// 4-realm badges/ports, and GDI/HWND cleanup on <see cref="MainForm"/>.
/// </summary>
[TestFixture]
[SupportedOSPlatform("windows")]
[Apartment(ApartmentState.STA)]
public sealed class LauncherLayoutAndRefreshTests
{
    [TestCase(980, 712, 1.00F, "en")]
    [TestCase(980, 712, 1.25F, "en")]
    [TestCase(980, 712, 1.50F, "en")]
    [TestCase(980, 712, 2.00F, "en")]
    [TestCase(980, 712, 1.00F, "vi")]
    [TestCase(980, 712, 1.25F, "vi")]
    [TestCase(980, 712, 1.50F, "vi")]
    [TestCase(980, 712, 2.00F, "vi")]
    [TestCase(760, 560, 1.00F, "en")]
    [TestCase(760, 560, 1.50F, "en")]
    [TestCase(760, 560, 2.00F, "en")]
    [TestCase(760, 560, 1.00F, "vi")]
    [TestCase(760, 560, 1.50F, "vi")]
    [TestCase(760, 560, 2.00F, "vi")]
    public void MainForm_RightServersColumnAndPlayButton_FitWithoutClippingAtDpiScales(int baseWidth, int baseHeight, float scale, string language)
    {
        var server = CreateSampleServer("srv-dpi", "HenryN Mu Online", "offline", "1.0.8");
        server.Notices = new List<ServerNoticeItem>
        {
            new() { Title = "Maintenance", Summary = "Server maintenance notice", PublishedAt = "2026-12-26" },
        };
        using var http = new HttpClient(new AsyncStubHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound))));
        using var form = new MainForm(null, http)
        {
            ShowInTaskbar = false,
            StartPosition = FormStartPosition.Manual,
            Location = new Point(-32000, -32000),
            SuppressMessageBoxesForTests = true,
            SkipCatalogSaveForTests = true,
            TestDpiScale = scale,
        };
        form.SetTestServers(new[] { server });
        form.SetLanguage(language);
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
            var signInHintLbl = GetPrivateField<Label>(form, "_signInHintLabel");
            var secTable = GetPrivateField<TableLayoutPanel>(form, "_secondaryWebTable");
            var signInBtn = GetPrivateField<Button>(form, "_signInWebsiteButton");
            var heroPanel = GetPrivateField<Panel>(form, "_heroPanel");
            var heroHeadline = GetPrivateField<Label>(form, "_heroHeadlineLabel");
            var heroSubtitle = GetPrivateField<Label>(form, "_heroSubtitleLabel");
            var heroActions = GetPrivateField<FlowLayoutPanel>(form, "_heroActionsPanel");
            var viewNewsBtn = GetPrivateField<Button>(form, "_viewServerNewsButton");
            var resumeBtn = GetPrivateField<Button>(form, "_resumeButton");
            var newsCard = GetPrivateField<Panel>(form, "_newsPreviewCard");
            var newsHeader = GetPrivateField<Label>(form, "_newsHeaderLabel");
            var cachedBadge = GetPrivateField<Label>(form, "_cachedNewsBadgeLabel");
            var viewAllBtn = GetPrivateField<Button>(form, "_viewAllNewsButton");
            var newsInner = GetPrivateField<Panel>(form, "_newsPreviewInnerPanel");

            var cardInForm = ToAncestorClientRect(playCard, form);
            var menuInForm = ToAncestorClientRect(menuBtn, form);
            var signInHintInForm = ToAncestorClientRect(signInHintLbl, form);
            var playInForm = ToAncestorClientRect(playBtn, form);
            var secInForm = ToAncestorClientRect(secTable, form);

            Assert.Multiple(() =>
            {
                Assert.That(bodyHost.HorizontalScroll.Visible, Is.False, $"Horizontal scrollbar appeared at {baseWidth}x{baseHeight} ({scale:P0}, {language})");
                Assert.That(cardsPanel.HorizontalScroll.Visible, Is.False, $"Server cards horizontal scrollbar appeared at {baseWidth}x{baseHeight} ({scale:P0}, {language})");
                Assert.That(cardInForm.Right, Is.LessThanOrEqualTo(form.ClientSize.Width), $"_playBoxCard clipped horizontally: {cardInForm} vs {form.ClientSize}");
                Assert.That(menuInForm.Right, Is.LessThanOrEqualTo(cardInForm.Right), "_serverMenuButton clipped inside _playBoxCard");
                Assert.That(menuInForm.Right, Is.LessThanOrEqualTo(form.ClientSize.Width), "_serverMenuButton clipped outside form");
                Assert.That(menuBtn.Width, Is.GreaterThanOrEqualTo((int)Math.Round(40F * scale)), "_serverMenuButton width < 40px touch target");
                Assert.That(menuBtn.Height, Is.GreaterThanOrEqualTo((int)Math.Round(40F * scale)), "_serverMenuButton height < 40px touch target");
                foreach (var chip in chipsPanel.Controls.OfType<Button>())
                {
                    Assert.That(chip.Height, Is.GreaterThanOrEqualTo((int)Math.Round(40F * scale)), $"Season chip '{chip.Text}' height < 40px touch target");
                }

                var settingsBtn = GetPrivateField<Button>(form, "_settingsButton");
                var supportBtn = GetPrivateField<Button>(form, "_supportButton");
                var langBtn = GetPrivateField<Button>(form, "_langToggleButton");
                var usePasswordBtn = GetPrivateField<Button>(form, "_usePasswordButton");
                var playInBrowserBtn = GetPrivateField<Button>(form, "_playInBrowserButton");
                var minTouchH = (int)Math.Round(40F * scale);
                foreach (var b in new[] { settingsBtn, supportBtn, langBtn, viewNewsBtn, resumeBtn, viewAllBtn, signInBtn, playInBrowserBtn, usePasswordBtn })
                {
                    Assert.That(b.Height, Is.GreaterThanOrEqualTo(minTouchH), $"Button '{b.Text}' height {b.Height} < {minTouchH} at {scale:P0} ({language})");
                }
                Assert.That(signInHintLbl.Visible, Is.True, "_signInHintLabel must stay visible above _playButton");
                Assert.That(signInHintLbl.UseMnemonic, Is.False);
                Assert.That(signInHintLbl.Text, Is.EqualTo(LauncherLocalization.Get("JoinSignInHint", language)));
                Assert.That(signInHintInForm.Left, Is.GreaterThanOrEqualTo(cardInForm.Left));
                Assert.That(signInHintInForm.Right, Is.LessThanOrEqualTo(cardInForm.Right), "_signInHintLabel clipped inside _playBoxCard");
                Assert.That(signInHintInForm.Bottom, Is.LessThanOrEqualTo(playInForm.Top), "_signInHintLabel must be above _playButton");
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

                Assert.That(heroHeadline.UseMnemonic, Is.False);
                Assert.That(heroSubtitle.UseMnemonic, Is.False);
                Assert.That(viewNewsBtn.UseMnemonic, Is.False);
                Assert.That(resumeBtn.UseMnemonic, Is.False);
                Assert.That(newsHeader.UseMnemonic, Is.False);
                Assert.That(cachedBadge.UseMnemonic, Is.False);
                Assert.That(viewAllBtn.UseMnemonic, Is.False);

                Assert.That(heroHeadline.Bottom, Is.LessThanOrEqualTo(heroSubtitle.Top), $"Hero headline overlapped subtitle ({language}, {scale:P0})");
                Assert.That(heroSubtitle.Bottom, Is.LessThanOrEqualTo(heroActions.Top), $"Hero subtitle overlapped actions ({language}, {scale:P0})");
                Assert.That(heroActions.Bottom, Is.LessThanOrEqualTo(heroPanel.ClientSize.Height), $"Hero actions clipped vertically ({language}, {scale:P0})");

                Assert.That(newsInner.Height, Is.GreaterThanOrEqualTo(90), $"_newsPreviewInnerPanel crushed ({newsInner.Height}px at {baseWidth}x{baseHeight}, {scale:P0}, {language})");
                if (cachedBadge.Visible)
                {
                    Assert.That(cachedBadge.Bounds.IntersectsWith(newsHeader.Bounds), Is.False, "Cached badge overlapped news header");
                    Assert.That(cachedBadge.Bounds.IntersectsWith(viewAllBtn.Bounds), Is.False, "Cached badge overlapped View all button");
                    Assert.That(cachedBadge.Bounds.IntersectsWith(newsInner.Bounds), Is.False, "Cached badge overlapped news preview panel");
                    Assert.That(cachedBadge.Right, Is.LessThanOrEqualTo(newsCard.ClientSize.Width), "Cached badge clipped horizontally");
                }
                Assert.That(viewAllBtn.Right, Is.LessThanOrEqualTo(newsCard.ClientSize.Width), "View all button clipped horizontally");
                var viewAllMeasured = TextRenderer.MeasureText(viewAllBtn.Text, viewAllBtn.Font, Size.Empty, TextFormatFlags.NoPrefix);
                Assert.That(viewAllBtn.Width, Is.GreaterThanOrEqualTo(viewAllMeasured.Width), $"View all button too narrow for '{viewAllBtn.Text}' ({language}, {scale:P0})");
            });

            if (baseHeight >= 712 && form.ClientSize.Height >= (int)Math.Round(baseHeight * scale * 0.9F))
            {
                Assert.That(bodyHost.VerticalScroll.Visible, Is.False, $"Vertical scrollbar appeared at {baseWidth}x{baseHeight} ({scale:P0}, {language})");
                Assert.That(cardInForm.Bottom, Is.LessThanOrEqualTo(form.ClientSize.Height), $"_playBoxCard clipped vertically at {baseWidth}x{baseHeight} ({scale:P0}, {language})");
                Assert.That(signInHintInForm.Bottom, Is.LessThanOrEqualTo(bodyHost.Bottom), "_signInHintLabel clipped below fold without scrolling");
                Assert.That(playInForm.Bottom, Is.LessThanOrEqualTo(form.ClientSize.Height), "_playButton clipped below fold");
                Assert.That(secInForm.Bottom, Is.LessThanOrEqualTo(form.ClientSize.Height), "_secondaryWebTable clipped below fold");
            }

            // Every wrapped realm chip must fit vertically inside _realmChipsPanel with zero clipping.
            var chips = chipsPanel.Controls.OfType<Button>().ToArray();
            Assert.That(chips.Length, Is.EqualTo(4));
            foreach (var chip in chips)
            {
                Assert.That(chip.Bottom, Is.LessThanOrEqualTo(chipsPanel.ClientSize.Height + 1), $"Realm chip '{chip.Text}' clipped vertically ({chip.Bounds} vs {chipsPanel.ClientSize})");
                Assert.That(chip.Right, Is.LessThanOrEqualTo(chipsPanel.ClientSize.Width + 1), $"Realm chip '{chip.Text}' clipped horizontally ({chip.Bounds} vs {chipsPanel.ClientSize})");
            }

            // Verify enabled gold Play button actually paints visible dark ink text (not an empty yellow box).
            server.Status = "online";
            form.SelectServer(server, refreshDetails: false);
            Application.DoEvents();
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
            using (var newsModal = form.CreateNewsModal(server))
            {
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

            // Verify ConfirmUpdate modal never clips EN or VI CTA text ("Cập nhật rồi chơi") at 100%-200% DPI.
            using (var confirmModal = form.CreateConfirmUpdateDialog(server, "2.0.0"))
            {
                confirmModal.ShowInTaskbar = false;
                confirmModal.StartPosition = FormStartPosition.Manual;
                confirmModal.Location = new Point(-32000, -32000);
                confirmModal.Show();
                if (scale > 1.01F)
                {
                    confirmModal.Scale(new SizeF(scale, scale));
                }

                confirmModal.PerformLayout();
                Application.DoEvents();
                var okBtn = (Button)confirmModal.AcceptButton!;
                var measured = TextRenderer.MeasureText(okBtn.Text, okBtn.Font, Size.Empty, TextFormatFlags.NoPrefix);
                Assert.Multiple(() =>
                {
                    Assert.That(okBtn.UseMnemonic, Is.False);
                    Assert.That(okBtn.Width, Is.GreaterThanOrEqualTo(measured.Width), $"ConfirmUpdate CTA too narrow for '{okBtn.Text}' ({language}, {scale:P0})");
                    var okRect = ToAncestorClientRect(okBtn, confirmModal);
                    Assert.That(okRect.Right, Is.LessThanOrEqualTo(confirmModal.ClientSize.Width), $"ConfirmUpdate CTA clipped horizontally ({okRect} vs {confirmModal.ClientSize})");
                    Assert.That(okRect.Bottom, Is.LessThanOrEqualTo(confirmModal.ClientSize.Height), $"ConfirmUpdate CTA clipped vertically ({okRect} vs {confirmModal.ClientSize})");
                });
                confirmModal.Close();
            }

            // Verify AddServer and Support modals keep buttons inside client bounds across 100%-200% DPI.
            using (var addModal = form.CreateAddServerDialog(out var urlBox))
            {
                addModal.ShowInTaskbar = false;
                addModal.StartPosition = FormStartPosition.Manual;
                addModal.Location = new Point(-32000, -32000);
                addModal.Show();
                if (scale > 1.01F)
                {
                    addModal.Scale(new SizeF(scale, scale));
                }

                addModal.PerformLayout();
                Application.DoEvents();
                var okRect = ToAncestorClientRect((Control)addModal.AcceptButton!, addModal);
                var boxRect = ToAncestorClientRect(urlBox, addModal);
                Assert.Multiple(() =>
                {
                    Assert.That(boxRect.Right, Is.LessThanOrEqualTo(addModal.ClientSize.Width));
                    Assert.That(okRect.Right, Is.LessThanOrEqualTo(addModal.ClientSize.Width));
                    Assert.That(okRect.Bottom, Is.LessThanOrEqualTo(addModal.ClientSize.Height));
                });
                addModal.Close();
            }

            using (var supportModal = form.CreateSupportDialog())
            {
                supportModal.ShowInTaskbar = false;
                supportModal.StartPosition = FormStartPosition.Manual;
                supportModal.Location = new Point(-32000, -32000);
                supportModal.Show();
                if (scale > 1.01F)
                {
                    supportModal.Scale(new SizeF(scale, scale));
                }

                supportModal.PerformLayout();
                Application.DoEvents();
                var supportScroll = supportModal.Controls.OfType<Panel>().Single();
                var supportStack = supportScroll.Controls.OfType<TableLayoutPanel>().Single();
                Assert.That(supportStack.Width, Is.LessThanOrEqualTo(supportScroll.ClientSize.Width));
                supportModal.Close();
            }
        }
        finally
        {
            form.Close();
        }
    }

    [Test]
    public async Task OnShown_WithPendingTicket_DoesNotCancelJoinedLauncherInfoRefreshAsync()
    {
        var infoHits = 0;
        var launchCalled = 0;
        var infoGate = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);

        using var http = new HttpClient(new AsyncStubHandler(async req =>
        {
            if (req.RequestUri!.AbsolutePath == "/api/website/launcher-info")
            {
                Interlocked.Increment(ref infoHits);
                return await infoGate.Task.ConfigureAwait(false);
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }));

        var tmpDir = Path.Combine(Path.GetTempPath(), "hnmo-join-race-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmpDir);
        File.WriteAllText(Path.Combine(tmpDir, "version.txt"), "1.0.6");
        try
        {
            var join = new JoinRequest("127.0.0.1", 1, "Join Realm", "s6", "http://join-race.test", "srv-join", "alice", "secret-ticket");
            using var form = new MainForm(join, http, tmpDir)
            {
                HubLatestUrl = null,
                ShowInTaskbar = false,
                StartPosition = FormStartPosition.Manual,
                Location = new Point(-32000, -32000),
                SuppressMessageBoxesForTests = true,
                SkipCatalogSaveForTests = true,
                LaunchHookForTests = (_, _, _) =>
                {
                    Interlocked.Increment(ref launchCalled);
                    return true;
                },
            };

            var joined = form.SelectedServer!;
            joined.ServerVersion = "1.0.6";
            form.Show();
            try
            {
                await PumpUntilAsync(() => Volatile.Read(ref infoHits) >= 1, TimeSpan.FromSeconds(5)).ConfigureAwait(true);
                Assert.That(Volatile.Read(ref infoHits), Is.EqualTo(1), "OnShown must not trigger a competing launcher-info refresh that cancels HandleJoinedServerAsync.");

                infoGate.SetResult(JsonResponse("""{"serverId":"srv-join","name":"Join Realm","status":"online","connectPort":1,"playersOnline":5,"version":"vv1.0.9"}"""));
                await PumpUntilAsync(() => joined.ServerVersion == "1.0.9" && form.LaunchBlockedCountForTests >= 1, TimeSpan.FromSeconds(5)).ConfigureAwait(true);

                Assert.Multiple(() =>
                {
                    Assert.That(joined.ServerVersion, Is.EqualTo("1.0.9"));
                    Assert.That(Volatile.Read(ref launchCalled), Is.EqualTo(0), "Join must not launch stale client when live launcher-info reports 1.0.9.");
                    Assert.That(form.LastDialogMessageForTests, Does.Contain("1.0.9"));
                    Assert.That(form.LastDialogMessageForTests, Does.Not.Contain("{0}"));
                });
            }
            finally
            {
                form.Close();
            }
        }
        finally
        {
            Directory.Delete(tmpDir, recursive: true);
        }
    }

    [Test]
    public async Task ResumeButtonClick_AwaitsLiveLauncherInfoBeforeEvaluatingPrimaryCtaAsync()
    {
        var infoHits = 0;
        var resumeHitStarted = 0;
        var launchCalled = 0;
        var gateResume = 0;
        var infoGate = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);

        using var http = new HttpClient(new AsyncStubHandler(async req =>
        {
            if (req.RequestUri!.AbsolutePath == "/api/website/launcher-info")
            {
                Interlocked.Increment(ref infoHits);
                if (Volatile.Read(ref gateResume) == 1)
                {
                    Interlocked.Exchange(ref resumeHitStarted, 1);
                    return await infoGate.Task.ConfigureAwait(false);
                }

                return JsonResponse("""{"serverId":"srv-resume","name":"Resume Realm","status":"online","connectPort":1,"playersOnline":3,"version":"1.0.6"}""");
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }));

        var tmpDir = Path.Combine(Path.GetTempPath(), "hnmo-resume-race-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmpDir);
        File.WriteAllText(Path.Combine(tmpDir, "version.txt"), "1.0.6");
        try
        {
            var server = CreateSampleServer("srv-resume", "Resume Realm", "online", "1.0.6");
            server.WebsiteUrl = "http://resume-race.test";
            using var form = new MainForm(null, http, tmpDir)
            {
                HubLatestUrl = null,
                ShowInTaskbar = false,
                StartPosition = FormStartPosition.Manual,
                Location = new Point(-32000, -32000),
                SuppressMessageBoxesForTests = true,
                SkipCatalogSaveForTests = true,
                LaunchHookForTests = (_, _, _) =>
                {
                    Interlocked.Increment(ref launchCalled);
                    return true;
                },
            };
            form.SetTestServers(new[] { server });
            form.Show();
            try
            {
                await PumpUntilAsync(() => Volatile.Read(ref infoHits) >= 1, TimeSpan.FromSeconds(5)).ConfigureAwait(true);

                Volatile.Write(ref gateResume, 1);
                var resumeBtn = GetPrivateField<Button>(form, "_resumeButton");
                resumeBtn.PerformClick();

                await PumpUntilAsync(() => Volatile.Read(ref resumeHitStarted) == 1, TimeSpan.FromSeconds(5)).ConfigureAwait(true);
                Assert.That(Volatile.Read(ref launchCalled), Is.EqualTo(0), "Resume must await live launcher-info before executing primary CTA.");

                infoGate.SetResult(JsonResponse("""{"serverId":"srv-resume","name":"Resume Realm","status":"online","connectPort":1,"playersOnline":3,"version":"1.0.9"}"""));
                await PumpUntilAsync(() => server.ServerVersion == "1.0.9" && form.LaunchBlockedCountForTests >= 1, TimeSpan.FromSeconds(5)).ConfigureAwait(true);

                Assert.Multiple(() =>
                {
                    Assert.That(server.ServerVersion, Is.EqualTo("1.0.9"));
                    Assert.That(Volatile.Read(ref launchCalled), Is.EqualTo(0));
                    Assert.That(form.LastDialogMessageForTests, Does.Contain("1.0.9"));
                    Assert.That(form.LastDialogMessageForTests, Does.Not.Contain("{0}"));
                });
            }
            finally
            {
                form.Close();
            }
        }
        finally
        {
            Directory.Delete(tmpDir, recursive: true);
        }
    }

    [Test]
    public async Task PostUpdateAndRepair_RefreshLauncherInfo_AndFormatManifestTargetVersionAsync()
    {
        var infoHits = 0;
        var advertisedVersion = "1.0.6";
        var (keyPair, pubPem) = ClientUpdaterHardeningTests.GenerateTestEd25519KeyPair();
        var payloadBytes = "HNMO-UPDATED-BYTES"u8.ToArray();
        var payloadSha = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(payloadBytes)).ToLowerInvariant();
        var manifestBytes = Encoding.UTF8.GetBytes(System.Text.Json.JsonSerializer.Serialize(new
        {
            version = "1.0.9",
            minVersion = "1.0.9",
            forceUpdate = true,
            brandName = "Update Realm",
            files = new[]
            {
                new { path = "Data/patch.txt", sha256 = payloadSha, size = payloadBytes.Length },
            },
        }));
        var manifestSigBytes = ClientUpdaterHardeningTests.SignJsonDetached(keyPair, pubPem, manifestBytes);

        using var http = new HttpClient(new AsyncStubHandler(req =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (path == "/api/website/launcher-info")
            {
                Interlocked.Increment(ref infoHits);
                return Task.FromResult(JsonResponse(
                    $$"""{"serverId":"srv-upd","name":"Update Realm","status":"online","connectPort":1,"playersOnline":9,"version":"{{advertisedVersion}}"}"""));
            }

            if (path == "/api/client-update/manifest.json")
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(manifestBytes) { Headers = { ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json") } },
                });
            }

            if (path == "/api/client-update/manifest.json.sig")
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(manifestSigBytes) { Headers = { ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json") } },
                });
            }

            if (path == "/api/client-update/files/Data/patch.txt")
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(payloadBytes),
                });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }));

        var tmpDir = Path.Combine(Path.GetTempPath(), "hnmo-post-upd-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmpDir);
        File.WriteAllText(Path.Combine(tmpDir, "version.txt"), "1.0.6");
        try
        {
            var server = new SavedServerEntry
            {
                ServerId = "srv-upd",
                Name = "Update Realm",
                Host = "127.0.0.1",
                Port = 1,
                WebsiteUrl = "https://upd.test",
                Status = "online",
                ServerVersion = "1.0.6",
            };
            using var form = new MainForm(null, http, tmpDir)
            {
                HubLatestUrl = null,
                TrustedPublicKeysPem = new[] { pubPem },
                SuppressMessageBoxesForTests = true,
                SkipCatalogSaveForTests = true,
            };
            form.SetTestServers(new[] { server });
            form.CreateControl();

            // 1. ConfirmClientUpdate uses manifestCheck.TargetVersion ("1.0.9") when s.ServerVersion is stale ("1.0.6"), in EN & VI, without literal "{0}".
            await form.ExecutePrimaryCtaForTestsAsync(server).ConfigureAwait(true);
            Assert.Multiple(() =>
            {
                Assert.That(form.LastDialogMessageForTests, Does.Contain("1.0.9"));
                Assert.That(form.LastDialogMessageForTests, Does.Not.Contain("{0}"));
            });

            form.SetLanguage("vi");
            await form.ExecutePrimaryCtaForTestsAsync(server).ConfigureAwait(true);
            Assert.Multiple(() =>
            {
                Assert.That(form.LastDialogMessageForTests, Does.Contain("1.0.9"));
                Assert.That(form.LastDialogMessageForTests, Does.Not.Contain("{0}"));
            });

            // 2. Completing in-process update refreshes /api/website/launcher-info.
            advertisedVersion = "1.0.9";
            var updated = await form.RunClientUpdateForTestsAsync(server).ConfigureAwait(true);
            Assert.Multiple(() =>
            {
                Assert.That(updated, Is.True);
                Assert.That(Volatile.Read(ref infoHits), Is.EqualTo(1));
                Assert.That(server.ServerVersion, Is.EqualTo("1.0.9"));
                Assert.That(GetPrivateField<Label>(form, "_serverMetaLabel").Text, Does.Contain("v1.0.9"));
                Assert.That(GetPrivateField<Label>(form, "_serverMetaLabel").Text, Does.Not.Contain("vv1.0.9"));
            });

            // 3. Completing in-process repair refreshes /api/website/launcher-info.
            Directory.CreateDirectory(Path.Combine(tmpDir, "game"));
            Directory.CreateDirectory(Path.Combine(tmpDir, "Data"));
            File.WriteAllText(Path.Combine(tmpDir, "game", "HNMO-game.exe"), "exe");
            var (pakBytes, pakManifestBytes) = ClientUpdaterHardeningTests.BuildValidPak();
            var pakSigBytes = ClientUpdaterHardeningTests.SignJsonDetached(keyPair, pubPem, pakManifestBytes, PakRepairAndUpdater.PakSignDomain);
            TestClientPacks.WriteOthers(tmpDir);
            File.WriteAllBytes(Path.Combine(tmpDir, "Data", "hnmo.pak"), pakBytes);
            File.WriteAllBytes(Path.Combine(tmpDir, "Data", "hnmo.pak.manifest.json"), pakManifestBytes);
            File.WriteAllBytes(Path.Combine(tmpDir, "Data", "hnmo.pak.manifest.json.sig"), pakSigBytes);

            advertisedVersion = "1.0.10";
            await form.RepairForTestsAsync().ConfigureAwait(true);
            Assert.Multiple(() =>
            {
                Assert.That(Volatile.Read(ref infoHits), Is.EqualTo(2));
                Assert.That(server.ServerVersion, Is.EqualTo("1.0.10"));
                Assert.That(GetPrivateField<Label>(form, "_serverMetaLabel").Text, Does.Contain("v1.0.10"));
            });
        }
        finally
        {
            Directory.Delete(tmpDir, recursive: true);
        }
    }

    [Test]
    public async Task FetchLauncherInfo_And_CompareVersions_NormalizeVersionsAndMapAllFourRealmsAsync()
    {
        var json = """
            {
              "serverId": "srv-realms",
              "name": "Four Realms",
              "status": "online",
              "connectPort": 44406,
              "version": "vv1.2.3-rc.1+build.9",
              "seasons": [
                { "id": "s6", "online": true },
                { "id": "s9", "online": true },
                { "id": "arena", "online": true },
                { "id": "classic", "online": true },
                { "id": "custom", "online": true }
              ]
            }
            """;
        using var http = new HttpClient(new AsyncStubHandler(_ => Task.FromResult(JsonResponse(json))));
        var entry = await ServerCatalog.FetchLauncherInfoAsync(http, "http://realms.test").ConfigureAwait(false);
        Assert.That(entry, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(entry!.ServerVersion, Is.EqualTo("1.2.3-rc.1+build.9"));
            Assert.That(entry.Seasons.Select(s => (s.Id, s.Badge, s.Port)).ToArray(), Is.EqualTo(new[]
            {
                ("s6", "S6.3", 44406),
                ("s9", "S9", 44506),
                ("arena", "Arena", 44606),
                ("classic", "Classic", 44706),
                ("custom", "CUSTOM", 44406),
            }));

            var fallback = MainForm.BuildOfflineFallbackSeasons(44406);
            Assert.That(fallback.Select(s => (s.Id, s.Badge, s.Port)).ToArray(), Is.EqualTo(new[]
            {
                ("s6", "S6.3", 44406),
                ("s9", "S9", 44506),
                ("arena", "Arena", 44606),
                ("classic", "Classic", 44706),
            }));

            Assert.That(ClientHostUpdater.CompareVersions("1.0.0", "1.0.0-rc.1"), Is.GreaterThan(0));
            Assert.That(ClientHostUpdater.CompareVersions("1.0.0-rc.1", "1.0.0-beta.11"), Is.GreaterThan(0));
            Assert.That(ClientHostUpdater.CompareVersions("1.0.0-beta.11", "1.0.0-beta.2"), Is.GreaterThan(0));
            Assert.That(ClientHostUpdater.CompareVersions("1.0.0-alpha.10", "1.0.0-alpha.2"), Is.GreaterThan(0));
            Assert.That(ClientHostUpdater.CompareVersions("1.0.0-alpha.1", "1.0.0-alpha"), Is.GreaterThan(0));
            Assert.That(ClientHostUpdater.CompareVersions("1.0.0+build.1", "1.0.0+build.2"), Is.EqualTo(0));
            Assert.That(ClientHostUpdater.CompareVersions("1.0.0-alpha+001", "1.0.0-alpha+002"), Is.EqualTo(0));
            Assert.That(ClientHostUpdater.CompareVersions("vv1.0.10", "v1.0.2"), Is.GreaterThan(0));
            Assert.That(ClientHostUpdater.CompareVersions("1.2", "1.2.0"), Is.EqualTo(0));
        });
    }

    [Test]
    public void RebuildServerCardsAndChips_CachesFontsAndDisposesDetachedControlsSynchronously()
    {
        var server = CreateSampleServer("srv-mem", "Memory Test", "online", "v1.0.8");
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
            var chipsPanel = GetPrivateField<FlowLayoutPanel>(form, "_realmChipsPanel");
            var firstChip = chipsPanel.Controls.OfType<Button>().First();
            var firstFont = firstChip.Font;
            var metaLabel = GetPrivateField<Label>(form, "_serverMetaLabel");

            Assert.That(metaLabel.Text, Does.Contain("v1.0.8"));
            Assert.That(metaLabel.Text, Does.Not.Contain("vv1.0.8"));

            form.SetLanguage("vi");
            var secondChip = chipsPanel.Controls.OfType<Button>().First();
            Assert.Multiple(() =>
            {
                Assert.That(firstChip.IsDisposed, Is.True, "Detached realm chip must be disposed synchronously without waiting for BeginInvoke.");
                Assert.That(ReferenceEquals(firstFont, secondChip.Font), Is.True, "Rebuilt realm chips must reuse cached Font instances.");
            });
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
                new ServerSeasonOption { Id = "arena", Name = "Arena", Badge = "Arena", Port = 44606, Online = true },
                new ServerSeasonOption { Id = "classic", Name = "Classic 0.97d", Badge = "Classic", Port = 44706, Online = true },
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

    [TestCase(96, "en")]
    [TestCase(120, "en")]
    [TestCase(144, "en")]
    [TestCase(192, "en")]
    [TestCase(96, "vi")]
    [TestCase(120, "vi")]
    [TestCase(144, "vi")]
    [TestCase(192, "vi")]
    public void MainForm_WmDpiChanged_FitsWithoutClippingAt100_125_150(int targetDpi, string language)
    {
        var server = CreateSampleServer(
            "srv-wm-dpi",
            language == "vi" ? "Máy Chủ MU Cổ Điển Siêu Dài Toàn Quốc" : "HenryN Mu Online",
            "maintenance",
            "1.0.8");
        server.MaintenanceNote = language == "vi"
            ? "Bảo trì nâng cấp hệ thống dữ liệu dự kiến hoàn tất lúc 21 giờ tối"
            : "Scheduled upgrade";
        server.Description = language == "vi"
            ? "Cụm máy chủ ổn định lâu dài dành cho người chơi yêu thích phiên bản cổ điển với tỷ lệ rơi đồ cân bằng."
            : "Classic balanced realm.";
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
        form.SetLanguage(language);
        form.Show();
        try
        {
            var scale = targetDpi / 96.0;
            var suggested = new NativeRect
            {
                Left = -32000,
                Top = -32000,
                Right = -32000 + (int)Math.Round(980 * scale),
                Bottom = -32000 + (int)Math.Round(712 * scale),
            };
            var rectPtr = Marshal.AllocHGlobal(Marshal.SizeOf<NativeRect>());
            try
            {
                Marshal.StructureToPtr(suggested, rectPtr, false);
                var wParam = new IntPtr((targetDpi << 16) | (targetDpi & 0xFFFF));
                SendMessage(form.Handle, 0x02E0, wParam, rectPtr);
            }
            finally
            {
                Marshal.FreeHGlobal(rectPtr);
            }

            form.PerformLayout();
            Application.DoEvents();

            var bodyHost = GetPrivateField<Panel>(form, "_bodyScrollHost");
            var playCard = GetPrivateField<Panel>(form, "_playBoxCard");
            var menuBtn = GetPrivateField<Button>(form, "_serverMenuButton");
            var cardsPanel = GetPrivateField<FlowLayoutPanel>(form, "_serverCardsPanel");
            var playBtn = GetPrivateField<Button>(form, "_playButton");
            var secTable = GetPrivateField<TableLayoutPanel>(form, "_secondaryWebTable");
            var newsCard = GetPrivateField<Panel>(form, "_newsPreviewCard");
            var heroPanel = GetPrivateField<Panel>(form, "_heroPanel");
            var viewNewsBtn = GetPrivateField<Button>(form, "_viewServerNewsButton");

            var cardInForm = ToAncestorClientRect(playCard, form);
            var menuInForm = ToAncestorClientRect(menuBtn, form);
            var playInForm = ToAncestorClientRect(playBtn, form);
            var secInForm = ToAncestorClientRect(secTable, form);
            var newsInForm = ToAncestorClientRect(newsCard, form);
            var viewNewsInHero = ToAncestorClientRect(viewNewsBtn, heroPanel);

            Assert.Multiple(() =>
            {
                Assert.That(bodyHost.HorizontalScroll.Visible, Is.False, $"Horizontal scrollbar appeared at {targetDpi} DPI ({language})");
                Assert.That(cardsPanel.HorizontalScroll.Visible, Is.False, $"Server cards horizontal scrollbar appeared at {targetDpi} DPI ({language})");
                Assert.That(cardInForm.Right, Is.LessThanOrEqualTo(form.ClientSize.Width), $"_playBoxCard clipped at {targetDpi} DPI ({language})");
                Assert.That(menuInForm.Right, Is.LessThanOrEqualTo(cardInForm.Right), $"_serverMenuButton clipped at {targetDpi} DPI ({language})");
                Assert.That(playInForm.Right, Is.LessThanOrEqualTo(cardInForm.Right), $"_playButton clipped at {targetDpi} DPI ({language})");
                Assert.That(secInForm.Right, Is.LessThanOrEqualTo(cardInForm.Right), $"_secondaryWebTable clipped at {targetDpi} DPI ({language})");
                Assert.That(newsInForm.Right, Is.LessThanOrEqualTo(cardInForm.Left), $"_newsPreviewCard overlaps right column at {targetDpi} DPI ({language})");
                Assert.That(viewNewsInHero.Right, Is.LessThanOrEqualTo(heroPanel.ClientSize.Width), $"_viewServerNewsButton clipped inside _heroPanel at {targetDpi} DPI ({language})");
            });

            var shotDir = Environment.GetEnvironmentVariable("HNMO_LAUNCHER_SHOT_DIR");
            if (!string.IsNullOrWhiteSpace(shotDir))
            {
                Directory.CreateDirectory(shotDir);
                var pct = (int)Math.Round(targetDpi * 100.0 / 96.0);
                using var shot = new Bitmap(form.Width, form.Height);
                form.DrawToBitmap(shot, new Rectangle(0, 0, form.Width, form.Height));
                shot.Save(Path.Combine(shotDir, $"launcher-{language}-{pct}.png"), System.Drawing.Imaging.ImageFormat.Png);
            }
        }
        finally
        {
            form.Close();
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [TestCase("en", "Paste")]
    [TestCase("vi", "Dán")]
    public void CreateAddServerDialog_PasteButton_TrimsAndValidatesWithoutPreReadingClipboard(string language, string expectedPasteText)
    {
        using var http = new HttpClient(new AsyncStubHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound))));
        var reads = 0;
        var nextClipboard = "   not a valid url   ";
        using var form = new MainForm(null, http)
        {
            ShowInTaskbar = false,
            StartPosition = FormStartPosition.Manual,
            Location = new Point(-32000, -32000),
            SuppressMessageBoxesForTests = true,
            SkipCatalogSaveForTests = true,
            ReadClipboardTextForTests = () =>
            {
                reads++;
                return nextClipboard;
            },
        };
        form.SetLanguage(language);

        using var dialog = form.CreateAddServerDialog(out var urlBox);
        dialog.Show();
        try
        {
            Application.DoEvents();
            Assert.That(reads, Is.EqualTo(0), "Opening dialog must not read clipboard before Paste is pressed.");

            var pasteBtn = dialog.Controls.Find("PasteServerUrlButton", searchAllChildren: true).OfType<Button>().Single();
            var errorLbl = dialog.Controls.Find("InvalidUrlErrorLabel", searchAllChildren: true).OfType<Label>().Single();
            Assert.That(pasteBtn.Text, Is.EqualTo(expectedPasteText));
            Assert.That(pasteBtn.Height, Is.GreaterThanOrEqualTo(40));

            pasteBtn.PerformClick();
            Application.DoEvents();
            Assert.That(reads, Is.EqualTo(1));
            Assert.That(urlBox.Text, Is.EqualTo("not a valid url"));
            Assert.That(errorLbl.Visible, Is.True);

            nextClipboard = "  https://play.example.com:8080  ";
            pasteBtn.PerformClick();
            Application.DoEvents();
            Assert.That(reads, Is.EqualTo(2));
            Assert.That(urlBox.Text, Is.EqualTo("https://play.example.com:8080"));
            Assert.That(errorLbl.Visible, Is.False);
        }
        finally
        {
            dialog.Close();
        }
    }

    [Test]
    public void MainForm_KeyboardNavigation_TabOrderEnterEscAndLanguageSwitch()
    {
        var s1 = CreateSampleServer("srv-1", "Alpha Realm", "online", "1.0.9");
        var s2 = CreateSampleServer("srv-2", "Beta Realm", "online", "1.0.9");
        using var http = new HttpClient(new AsyncStubHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound))));
        using var form = new MainForm(null, http)
        {
            ShowInTaskbar = false,
            StartPosition = FormStartPosition.Manual,
            Location = new Point(-32000, -32000),
            SuppressMessageBoxesForTests = true,
            SkipCatalogSaveForTests = true,
        };
        form.SetTestServers(new[] { s1, s2 });
        form.SetLanguage("en");
        form.Show();
        try
        {
            form.ConfigureTabOrder();
            Application.DoEvents();

            var settingsBtn = GetPrivateField<Button>(form, "_settingsButton");
            var supportBtn = GetPrivateField<Button>(form, "_supportButton");
            var langBtn = GetPrivateField<Button>(form, "_langToggleButton");
            var viewNewsBtn = GetPrivateField<Button>(form, "_viewServerNewsButton");
            var viewAllBtn = GetPrivateField<Button>(form, "_viewAllNewsButton");
            var menuBtn = GetPrivateField<Button>(form, "_serverMenuButton");
            var cardsPanel = GetPrivateField<FlowLayoutPanel>(form, "_serverCardsPanel");
            var chipsPanel = GetPrivateField<FlowLayoutPanel>(form, "_realmChipsPanel");
            var playBtn = GetPrivateField<Button>(form, "_playButton");
            var signInBtn = GetPrivateField<Button>(form, "_signInWebsiteButton");
            var playWebBtn = GetPrivateField<Button>(form, "_playInBrowserButton");
            var usePwdBtn = GetPrivateField<Button>(form, "_usePasswordButton");
            var userBox = GetPrivateField<TextBox>(form, "_usernameTextBox");
            var passBox = GetPrivateField<TextBox>(form, "_passwordTextBox");

            Assert.That(form.AcceptButton, Is.SameAs(playBtn), "Enter must trigger Play button.");

            static List<Control> WalkTabOrder(Form f)
            {
                var visited = new List<Control>();
                f.ActiveControl = null;
                for (var i = 0; i < 60; i++)
                {
                    if (!f.SelectNextControl(f.ActiveControl, forward: true, tabStopOnly: true, nested: true, wrap: true))
                    {
                        break;
                    }

                    var active = f.ActiveControl;
                    if (active is null || (visited.Count > 0 && ReferenceEquals(active, visited[0])))
                    {
                        break;
                    }

                    visited.Add(active);
                }

                return visited;
            }

            var tabOrder = WalkTabOrder(form);
            var expectedOrder = new List<Control> { settingsBtn, supportBtn, langBtn, viewNewsBtn };
            var resumeBtn = GetPrivateField<Button>(form, "_resumeButton");
            if (resumeBtn.Visible && resumeBtn.Enabled)
            {
                expectedOrder.Add(resumeBtn);
            }

            expectedOrder.Add(viewAllBtn);
            expectedOrder.Add(menuBtn);
            expectedOrder.AddRange(cardsPanel.Controls.Cast<Control>().Where(c => c.TabStop && c.Visible && c.Enabled));
            expectedOrder.AddRange(chipsPanel.Controls.Cast<Control>().Where(c => c.TabStop && c.Visible && c.Enabled));
            foreach (var c in new Control[] { playBtn, signInBtn, playWebBtn, usePwdBtn, form.DesktopShortcutCheckBoxForTests })
            {
                if (c.TabStop && c.Visible && c.Enabled)
                {
                    expectedOrder.Add(c);
                }
            }

            Assert.That(
                tabOrder,
                Is.EqualTo(expectedOrder),
                $"Tab order mismatch. Actual: [{string.Join(" | ", tabOrder.Select(c => c.Text))}]");

            // Focus second server card and send real WM_KEYDOWN Enter: must switch server, keep focus on card, and NOT click Play.
            var playClicked = false;
            playBtn.Click += (_, _) => playClicked = true;
            var secondCard = cardsPanel.Controls[1];
            secondCard.Focus();
            Application.DoEvents();
            Assert.That(form.ActiveControl, Is.SameAs(secondCard));

            const int WmKeyDown = 0x0100;
            SendMessage(secondCard.Handle, WmKeyDown, new IntPtr((int)Keys.Enter), IntPtr.Zero);
            Application.DoEvents();

            var selectedServer = GetPrivateField<SavedServerEntry>(form, "_selectedServer");
            Assert.That(selectedServer.Name, Is.EqualTo("Beta Realm"), "Enter on server card must select Beta Realm.");
            Assert.That(playClicked, Is.False, "Enter on server card must not press Play.");
            Assert.That(form.ActiveControl?.AccessibleName, Is.EqualTo("Beta Realm"), "Focus must stay on chosen server card after rebuild.");

            using var addDlg = form.CreateAddServerDialog(out _);
            Assert.That(addDlg.CancelButton, Is.Not.Null, "Add server dialog must have CancelButton for Esc.");

            // Verify nothing is lost after switching language
            s1.SelectedSeason = "s9";
            userBox.Text = "host_user";
            passBox.Text = "secret123";
            var beforeLang = WalkTabOrder(form);
            form.SetLanguage("vi");
            Application.DoEvents();

            Assert.That(s1.SelectedSeason, Is.EqualTo("s9"));
            Assert.That(userBox.Text, Is.EqualTo("host_user"));
            Assert.That(passBox.Text, Is.EqualTo("secret123"));
            var afterLang = WalkTabOrder(form);
            Assert.That(
                afterLang.Count,
                Is.EqualTo(beforeLang.Count),
                $"Tab-reachable controls preserved after language switch. Actual: [{string.Join(" | ", afterLang.Select(c => c.GetType().Name + ":" + c.Text))}]");
        }
        finally
        {
            form.Close();
        }
    }

    private static Rectangle ToAncestorClientRect(Control control, Control ancestor)
    {
        var topLeftScreen = control.Parent!.PointToScreen(control.Location);
        var topLeftAncestor = ancestor.PointToClient(topLeftScreen);
        return new Rectangle(topLeftAncestor, control.Size);
    }

    private static T GetPrivateField<T>(object instance, string fieldName) where T : class =>
        (T)instance.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(instance)!;

    /// <summary>Verifies that launcher dialogs fit without clipping in English and Vietnamese.</summary>
    [TestCase("en")]
    [TestCase("vi")]
    public void MainForm_Dialogs_FitWithoutClipping(string language)
    {
        var shotDir = Environment.GetEnvironmentVariable("HNMO_LAUNCHER_SHOT_DIR");
        var tempDir = Path.Combine(Path.GetTempPath(), "hnmo-dlg-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            using var settings = new ClientSettingsDialog(language, Path.Combine(tempDir, "config.ini"))
            {
                ShowInTaskbar = false,
                StartPosition = FormStartPosition.Manual,
                Location = new Point(-32000, -32000),
            };
            settings.Show();
            Application.DoEvents();
            Assert.That(settings.ClientSize.Width, Is.GreaterThanOrEqualTo(300));
            if (!string.IsNullOrWhiteSpace(shotDir))
            {
                Directory.CreateDirectory(shotDir);
                using var bmp = new Bitmap(settings.Width, settings.Height);
                settings.DrawToBitmap(bmp, new Rectangle(0, 0, settings.Width, settings.Height));
                bmp.Save(Path.Combine(shotDir, $"launcher-settings-{language}.png"), System.Drawing.Imaging.ImageFormat.Png);
            }
            settings.Close();

            using var http = new HttpClient(new AsyncStubHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound))));
            using var form = new MainForm(null, http)
            {
                ShowInTaskbar = false,
                StartPosition = FormStartPosition.Manual,
                Location = new Point(-32000, -32000),
                SuppressMessageBoxesForTests = true,
                SkipCatalogSaveForTests = true,
            };
            form.SetLanguage(language);
            using var addDlg = form.CreateAddServerDialog(out _);
            addDlg.ShowInTaskbar = false;
            addDlg.StartPosition = FormStartPosition.Manual;
            addDlg.Location = new Point(-32000, -32000);
            addDlg.Show();
            Application.DoEvents();
            Assert.That(addDlg.ClientSize.Width, Is.GreaterThanOrEqualTo(300));
            if (!string.IsNullOrWhiteSpace(shotDir))
            {
                using var bmp = new Bitmap(addDlg.Width, addDlg.Height);
                addDlg.DrawToBitmap(bmp, new Rectangle(0, 0, addDlg.Width, addDlg.Height));
                bmp.Save(Path.Combine(shotDir, $"launcher-add-server-{language}.png"), System.Drawing.Imaging.ImageFormat.Png);
            }
            addDlg.Close();
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }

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
