// <copyright file="PasswordFallbackLoginTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Tests;

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using HNMO.ClientLauncher;
using NUnit.Framework;

/// <summary>
/// Tests for the inline password fallback panel (<c>i501</c>): visibility across language switches,
/// show/hide password toggle, Enter key handling, direct <c>/portal/desktop-ticket</c> launch,
/// real bridge error mapping, and 100/150/200% scale layout preservation.
/// </summary>
[TestFixture]
[Apartment(ApartmentState.STA)]
public sealed class PasswordFallbackLoginTests
{
    /// <summary>
    /// Verifies that changing language while the password panel is closed or open keeps every inner
    /// field and button visible with non-zero height, and verifies show/hide password toggle.
    /// </summary>
    [Test]
    public void SetLanguage_WhileClosedOrOpen_KeepsPasswordFieldsVisibleWithNonZeroHeight()
    {
        using var form = CreateForm();
        form.Show();
        try
        {
            var usePwdBtn = GetField<Button>(form, "_usePasswordButton");
            var pwdPanel = GetField<Panel>(form, "_passwordRowPanel");
            var pwdTable = GetField<TableLayoutPanel>(form, "_passwordTable");
            var userBox = GetField<TextBox>(form, "_usernameTextBox");
            var passBox = GetField<TextBox>(form, "_passwordTextBox");
            var showBtn = GetField<Button>(form, "_showPasswordButton");
            var rememberBox = GetField<CheckBox>(form, "_rememberMeCheckBox");
            var signInBtn = GetField<Button>(form, "_passwordSignInPlayButton");

            Assert.That(form.IsPasswordRowVisible, Is.False);
            form.SetLanguage("vi");
            usePwdBtn.PerformClick();
            Application.DoEvents();

            Assert.That(form.IsPasswordRowVisible, Is.True);
            Assert.That(pwdPanel.Height, Is.GreaterThan(40));
            Assert.That(pwdTable.Visible, Is.True);
            Assert.That(userBox.Visible && userBox.Height > 0, Is.True);
            Assert.That(passBox.Visible && passBox.Height > 0, Is.True);
            Assert.That(showBtn.Visible && showBtn.Height > 0, Is.True);
            Assert.That(rememberBox.Visible && rememberBox.Height > 0, Is.True);
            Assert.That(signInBtn.Visible && signInBtn.Height > 0, Is.True);
            Assert.That(showBtn.Text, Is.EqualTo(LauncherLocalization.Get("ShowPassword", "vi")));
            Assert.That(signInBtn.Text, Is.EqualTo(LauncherLocalization.Get("SignInAndPlay", "vi")));

            form.SetLanguage("en");
            Application.DoEvents();
            Assert.That(form.IsPasswordRowVisible, Is.True);
            Assert.That(userBox.Visible && userBox.Height > 0, Is.True);
            Assert.That(passBox.Visible && passBox.Height > 0, Is.True);
            Assert.That(showBtn.Visible && showBtn.Height > 0, Is.True);
            Assert.That(signInBtn.Visible && signInBtn.Height > 0, Is.True);
            Assert.That(showBtn.Text, Is.EqualTo(LauncherLocalization.Get("ShowPassword", "en")));
            Assert.That(signInBtn.Text, Is.EqualTo(LauncherLocalization.Get("SignInAndPlay", "en")));

            Assert.That(passBox.UseSystemPasswordChar, Is.True);
            showBtn.PerformClick();
            Assert.That(passBox.UseSystemPasswordChar, Is.False);
            Assert.That(showBtn.Text, Is.EqualTo(LauncherLocalization.Get("HidePassword", "en")));
            showBtn.PerformClick();
            Assert.That(passBox.UseSystemPasswordChar, Is.True);
            Assert.That(showBtn.Text, Is.EqualTo(LauncherLocalization.Get("ShowPassword", "en")));
        }
        finally
        {
            form.Close();
        }
    }

    /// <summary>
    /// Verifies that Enter in the password field posts credentials directly to <c>/portal/desktop-ticket</c>
    /// (without <c>/portal/session</c>, cookies, or <c>X-HNMO-Session</c>), redeems the ticket, and launches
    /// without placing the password in arguments.
    /// </summary>
    /// <returns>The async test task.</returns>
    [Test]
    public async Task EnterInPasswordField_SignsInDirectlyWithDesktopTicket_WithoutSessionOrPasswordInArgs()
    {
        var requests = new List<(string Path, bool HasSessionHeader, bool HasCookieHeader, bool HasOriginHeader, string Body)>();
        var handler = new StubHttpHandler(req =>
        {
            var body = req.Content is null ? string.Empty : req.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            requests.Add((
                req.RequestUri!.AbsolutePath,
                req.Headers.Contains("X-HNMO-Session"),
                req.Headers.Contains("Cookie"),
                req.Headers.Contains("Origin"),
                body));

            if (req.RequestUri.AbsolutePath == "/portal/desktop-ticket")
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"ticket\":\"dt-one-time\",\"loginName\":\"hero1\"}", Encoding.UTF8, "application/json"),
                };
            }

            if (req.RequestUri.AbsolutePath == "/portal/desktop-ticket/redeem")
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"gameTicket\":\"gt-final-99\"}", Encoding.UTF8, "application/json"),
                };
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var http = new HttpClient(handler);
        using var form = CreateForm(http);
        var server = CreateFakeServer("https://play.example.test");
        string? launchedUser = null;
        string? launchedTicket = null;
        form.LaunchHookForTests = (_, user, ticket) =>
        {
            launchedUser = user;
            launchedTicket = ticket;
            return true;
        };

        form.Show();
        try
        {
            form.ApplyHostServerBrandForTests(server);
            GetField<Button>(form, "_usePasswordButton").PerformClick();
            GetField<TextBox>(form, "_usernameTextBox").Text = "hero1";
            var passBox = GetField<TextBox>(form, "_passwordTextBox");
            passBox.Text = "SecretPass!99";

            typeof(MainForm)
                .GetMethod("PasswordTextBoxKeyDown", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(form, new object?[] { passBox, new KeyEventArgs(Keys.Enter) });

            for (var i = 0; i < 60 && launchedTicket is null; i++)
            {
                Application.DoEvents();
                await Task.Delay(25).ConfigureAwait(true);
            }

            Assert.That(launchedUser, Is.EqualTo("hero1"));
            Assert.That(launchedTicket, Is.EqualTo("gt-final-99"));

            var portalCalls = requests.Where(r => r.Path.StartsWith("/portal/", StringComparison.Ordinal)).ToList();
            Assert.That(portalCalls.Select(r => r.Path), Is.EqualTo(new[]
            {
                "/portal/desktop-ticket",
                "/portal/desktop-ticket/redeem",
            }));
            Assert.That(portalCalls[0].HasSessionHeader, Is.False);
            Assert.That(portalCalls[0].HasCookieHeader, Is.False);
            Assert.That(portalCalls[0].HasOriginHeader, Is.False);

            using var doc = JsonDocument.Parse(portalCalls[0].Body);
            Assert.That(doc.RootElement.GetProperty("loginName").GetString(), Is.EqualTo("hero1"));
            Assert.That(doc.RootElement.GetProperty("password").GetString(), Is.EqualTo("SecretPass!99"));
            Assert.That(doc.RootElement.GetProperty("serverId").GetString(), Is.EqualTo("s1"));
            Assert.That(doc.RootElement.GetProperty("season").GetString(), Is.EqualTo("s6"));
            Assert.That(launchedTicket, Does.Not.Contain("SecretPass!99"));
        }
        finally
        {
            form.Close();
        }
    }

    /// <summary>
    /// Verifies error mapping for real <c>Portal.DesktopTicketAsync</c> bridge responses
    /// (401, 400, 403/409 with <c>messageEn</c>/<c>messageVi</c>, 429, 502, 503).
    /// </summary>
    /// <param name="statusCode">Simulated HTTP status code.</param>
    /// <param name="responseBody">Simulated JSON error body.</param>
    /// <param name="expectedTextVi">Expected Vietnamese error text (or localization key when prefixed with <c>key:</c>).</param>
    /// <returns>The async test task.</returns>
    [TestCase(HttpStatusCode.Unauthorized, "{\"error\":\"login\"}", "key:PasswordLoginWrongCredentials")]
    [TestCase(HttpStatusCode.BadRequest, "{\"error\":\"invalid_request\"}", "key:PasswordLoginInvalidFields")]
    [TestCase(HttpStatusCode.Forbidden, "{\"messageEn\":\"Blocked by host.\",\"messageVi\":\"Bị chặn bởi chủ server.\"}", "Bị chặn bởi chủ server.")]
    [TestCase(HttpStatusCode.Conflict, "{\"messageEn\":\"Realm busy.\",\"messageVi\":\"Cụm đang bận.\"}", "Cụm đang bận.")]
    [TestCase(HttpStatusCode.TooManyRequests, "{}", "key:PasswordLoginTooManyTries")]
    [TestCase(HttpStatusCode.BadGateway, "{\"error\":\"server\"}", "key:PasswordLoginWebsiteUnavailable")]
    [TestCase(HttpStatusCode.ServiceUnavailable, "{\"error\":\"temporary\"}", "key:PasswordLoginWebsiteUnavailable")]
    public async Task SignInWithPassword_RealBridgeErrors_ShowPlainLocalizedSentence(
        HttpStatusCode statusCode,
        string responseBody,
        string expectedTextVi)
    {
        var handler = new StubHttpHandler(_ => new HttpResponseMessage(statusCode)
        {
            Content = new StringContent(responseBody, Encoding.UTF8, "application/json"),
        });

        using var http = new HttpClient(handler);
        using var form = CreateForm(http);
        var server = CreateFakeServer("https://play.example.test");

        form.Show();
        try
        {
            form.SetLanguage("vi");
            form.ApplyHostServerBrandForTests(server);
            GetField<TextBox>(form, "_usernameTextBox").Text = "hero1";
            GetField<TextBox>(form, "_passwordTextBox").Text = "SecretPass!99";

            await form.SignInWithPasswordAndPlayAsync(server).ConfigureAwait(true);

            var expected = expectedTextVi.StartsWith("key:", StringComparison.Ordinal)
                ? LauncherLocalization.Get(expectedTextVi[4..], "vi")
                : expectedTextVi;
            Assert.That(form.LastDialogMessageForTests, Is.EqualTo(expected));
            Assert.That(form.LastDialogMessageForTests, Does.Not.Contain("SecretPass!99"));
        }
        finally
        {
            form.Close();
        }
    }

    /// <summary>
    /// Verifies that a server without a website shows the no-website message on password sign-in,
    /// while the big Play button still starts the game directly without a password.
    /// </summary>
    /// <returns>The async test task.</returns>
    [Test]
    public async Task NoWebsiteServer_ShowsPlainMessageOnPasswordSignIn_WhileBigPlayButtonStillWorks()
    {
        using var form = CreateForm();
        var server = CreateFakeServer(websiteUrl: null);
        var launched = false;
        string? launchedUser = null;
        string? launchedTicket = null;
        form.LaunchHookForTests = (_, user, ticket) =>
        {
            launched = true;
            launchedUser = user;
            launchedTicket = ticket;
            return true;
        };

        form.Show();
        try
        {
            form.ApplyHostServerBrandForTests(server);
            GetField<TextBox>(form, "_usernameTextBox").Text = "hero1";
            GetField<TextBox>(form, "_passwordTextBox").Text = "SecretPass!99";

            await form.SignInWithPasswordAndPlayAsync(server).ConfigureAwait(true);
            Assert.That(form.LastDialogMessageForTests, Is.EqualTo(LauncherLocalization.Get("PasswordLoginNoWebsite", "en")));
            Assert.That(launched, Is.False);

            await form.ExecutePrimaryCtaForTestsAsync(server).ConfigureAwait(true);

            Assert.That(launched, Is.True);
            Assert.That(launchedUser, Is.Null);
            Assert.That(launchedTicket, Is.Null);
        }
        finally
        {
            form.Close();
        }
    }

    /// <summary>
    /// Verifies that opening the password panel at 100%, 150%, and 200% scale (in EN, VI, and narrow window)
    /// keeps every row's height, prevents overlap, and keeps account and password fields identical in Left, Width, and Height.
    /// </summary>
    /// <param name="scaleFactor">UI scale multiplier (1.0, 1.5, or 2.0).</param>
    /// <param name="language">UI language (<c>en</c> or <c>vi</c>).</param>
    /// <param name="narrow">Whether to resize to a narrow window.</param>
    [TestCase(1.0F, "en", false)]
    [TestCase(1.5F, "en", false)]
    [TestCase(2.0F, "en", false)]
    [TestCase(1.0F, "vi", false)]
    [TestCase(2.0F, "vi", false)]
    [TestCase(1.0F, "vi", true)]
    public void OpenPasswordPanel_AtScale_KeepsEveryRowHeightEqualFieldsAndPreventsOverlap(
        float scaleFactor,
        string language,
        bool narrow)
    {
        using var form = CreateForm();
        form.Show();
        try
        {
            var server = CreateFakeServer("https://play.example.test");
            form.ApplyHostServerBrandForTests(server);
            form.SetLanguage(language);
            GetField<Button>(form, "_usePasswordButton").PerformClick();
            if (narrow)
            {
                form.Size = new Size(780, 620);
            }

            if (scaleFactor > 1.0F)
            {
                form.Scale(new SizeF(scaleFactor, scaleFactor));
            }

            typeof(MainForm)
                .GetMethod("RelayoutShellContent", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(form, null);
            Application.DoEvents();

            var playBoxTable = GetField<TableLayoutPanel>(form, "_playBoxTable");
            var serverCards = GetField<FlowLayoutPanel>(form, "_serverCardsPanel");
            var userBox = GetField<TextBox>(form, "_usernameTextBox");
            var passBox = GetField<TextBox>(form, "_passwordTextBox");
            var rememberRow = GetField<TableLayoutPanel>(form, "_rememberShowRow");
            var rememberBox = GetField<CheckBox>(form, "_rememberMeCheckBox");
            var showBtn = GetField<Button>(form, "_showPasswordButton");
            var signInBtn = GetField<Button>(form, "_passwordSignInPlayButton");

            Assert.That(serverCards.Height, Is.GreaterThanOrEqualTo(40), $"scale={scaleFactor}");
            Assert.That(signInBtn.Visible && signInBtn.Height > 0, Is.True, $"scale={scaleFactor}");

            // Account and password fields must have identical Left, Width, and Height.
            Assert.That(passBox.Left, Is.EqualTo(userBox.Left), $"Left mismatch at scale={scaleFactor}, lang={language}, narrow={narrow}");
            Assert.That(passBox.Width, Is.EqualTo(userBox.Width), $"Width mismatch at scale={scaleFactor}, lang={language}, narrow={narrow}");
            Assert.That(passBox.Height, Is.EqualTo(userBox.Height), $"Height mismatch at scale={scaleFactor}, lang={language}, narrow={narrow}");
            Assert.That(userBox.Width, Is.GreaterThan(80));

            // Tab order: account -> password -> remember -> show -> sign in
            Assert.That(userBox.TabIndex, Is.EqualTo(0));
            Assert.That(passBox.TabIndex, Is.EqualTo(1));
            Assert.That(rememberRow.TabIndex, Is.EqualTo(2));
            Assert.That(rememberBox.TabIndex, Is.EqualTo(0));
            Assert.That(showBtn.TabIndex, Is.EqualTo(1));
            Assert.That(signInBtn.TabIndex, Is.EqualTo(3));

            var visibleRows = playBoxTable.Controls
                .Cast<Control>()
                .Where(c => c.Visible)
                .OrderBy(c => playBoxTable.GetRow(c))
                .ToList();
            for (var i = 0; i < visibleRows.Count; i++)
            {
                Assert.That(visibleRows[i].Height, Is.GreaterThan(0), $"Row {visibleRows[i].Name} height at scale {scaleFactor}");
                if (i > 0)
                {
                    Assert.That(
                        visibleRows[i - 1].Bottom,
                        Is.LessThanOrEqualTo(visibleRows[i].Top),
                        $"Overlap between row {i - 1} and {i} at scale {scaleFactor}");
                }
            }

            var outDir = Environment.GetEnvironmentVariable("HNMO_I501_SCREENSHOT_DIR");
            if (!string.IsNullOrWhiteSpace(outDir))
            {
                Directory.CreateDirectory(outDir);
                var pct = (int)Math.Round(scaleFactor * 100);
                var suffix = narrow ? "narrow" : $"{pct}";
                SaveFormScreenshot(form, Path.Combine(outDir, $"after-{language}-{suffix}.png"));
            }
        }
        finally
        {
            form.Close();
        }
    }

    /// <summary>
    /// Verifies that at 100% DPI, the default launcher window does not show an unintended vertical scrollbar
    /// when closed or open, keeps the 4 realm chips on one row, and never clips the "Sign in and play"
    /// button against the footer even when resized to a shorter viewport.
    /// </summary>
    /// <param name="language">UI language (<c>en</c> or <c>vi</c>).</param>
    [TestCase("en")]
    [TestCase("vi")]
    public void DefaultWindow_At100PercentScale_HasNoScrollbarAndNoClippedButtonWhenPasswordOpen(string language)
    {
        using var form = CreateForm();
        form.Show();
        try
        {
            var server = CreateFakeServer("https://play.example.test");
            form.ApplyHostServerBrandForTests(server);
            form.SetLanguage(language);
            Application.DoEvents();

            var bodyHost = GetField<Panel>(form, "_bodyScrollHost");
            var playCard = GetField<Panel>(form, "_playBoxCard");
            var chipsPanel = GetField<FlowLayoutPanel>(form, "_realmChipsPanel");
            var usePwdBtn = GetField<Button>(form, "_usePasswordButton");
            var signInBtn = GetField<Button>(form, "_passwordSignInPlayButton");

            Assert.Multiple(() =>
            {
                Assert.That(form.IsPasswordRowVisible, Is.False);
                Assert.That(bodyHost.VerticalScroll.Visible, Is.False, $"Vertical scrollbar appeared at default 100% size ({language}, closed)");
                Assert.That(bodyHost.HorizontalScroll.Visible, Is.False, $"Horizontal scrollbar appeared at default 100% size ({language}, closed)");

                var chipTops = chipsPanel.Controls.OfType<Button>().Select(b => b.Top).Distinct().ToArray();
                Assert.That(chipTops.Length, Is.EqualTo(1), $"Expected 4 default realm chips on 1 row at 100% ({language})");
            });

            usePwdBtn.PerformClick();
            Application.DoEvents();

            var signInInHost = ToAncestorRect(signInBtn, bodyHost);
            var cardInHost = ToAncestorRect(playCard, bodyHost);
            Assert.Multiple(() =>
            {
                Assert.That(form.IsPasswordRowVisible, Is.True);
                Assert.That(bodyHost.VerticalScroll.Visible, Is.False, $"Vertical scrollbar appeared at default 100% size ({language}, password open)");
                Assert.That(bodyHost.HorizontalScroll.Visible, Is.False, $"Horizontal scrollbar appeared at default 100% size ({language}, password open)");
                Assert.That(signInInHost.Top, Is.GreaterThanOrEqualTo(0), "Sign in and play clipped above viewport");
                Assert.That(signInInHost.Bottom, Is.LessThanOrEqualTo(bodyHost.ClientSize.Height), "Sign in and play clipped below viewport");
                Assert.That(cardInHost.Bottom, Is.LessThanOrEqualTo(bodyHost.ClientSize.Height), "_playBoxCard clipped below viewport");
            });

            // Re-open in a shorter window (outer 760x560) where vertical scroll is required: Sign in and play must scroll cleanly into view.
            usePwdBtn.PerformClick();
            form.Size = new Size(760, 560);
            Application.DoEvents();
            usePwdBtn.PerformClick();
            Application.DoEvents();

            var compactSignInInHost = ToAncestorRect(signInBtn, bodyHost);
            Assert.Multiple(() =>
            {
                Assert.That(form.IsPasswordRowVisible, Is.True);
                Assert.That(compactSignInInHost.Top, Is.GreaterThanOrEqualTo(0), $"Sign in and play clipped at top in compact window ({language})");
                Assert.That(compactSignInInHost.Bottom, Is.LessThanOrEqualTo(bodyHost.ClientSize.Height), $"Sign in and play clipped at bottom in compact window ({language})");
            });
        }
        finally
        {
            form.Close();
        }
    }

    private static Rectangle ToAncestorRect(Control child, Control ancestor)
    {
        var pt = child.Location;
        var cur = child.Parent;
        while (cur is not null && !ReferenceEquals(cur, ancestor))
        {
            pt.Offset(cur.Location);
            cur = cur.Parent;
        }

        return new Rectangle(pt, child.Size);
    }

    private static MainForm CreateForm(HttpClient? httpClient = null)
    {
        return new MainForm(null, new ServerLogoLoader(), httpClient)
        {
            ShowInTaskbar = false,
            StartPosition = FormStartPosition.Manual,
            Location = new Point(-2000, -2000),
            SuppressMessageBoxesForTests = true,
            SkipCatalogSaveForTests = true,
            SkipConfirmUpdateForTests = true,
        };
    }

    private static SavedServerEntry CreateFakeServer(
        string? websiteUrl,
        string? accent = null,
        string? bg = null,
        string? panel = null,
        string? text = null)
    {
        return new SavedServerEntry
        {
            Name = "Test Realm",
            ServerId = "s1",
            Host = "127.0.0.1",
            Port = 44406,
            Status = "online",
            WebsiteUrl = websiteUrl,
            AccentColor = accent,
            BackgroundColor = bg,
            PanelColor = panel,
            TextColor = text,
        };
    }

    private static T GetField<T>(MainForm form, string name)
        where T : class
    {
        return (T)typeof(MainForm).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(form)!;
    }

    private static void SaveFormScreenshot(Form form, string path)
    {
        using var bmp = new Bitmap(form.Width, form.Height);
        form.DrawToBitmap(bmp, new Rectangle(0, 0, form.Width, form.Height));
        bmp.Save(path, ImageFormat.Png);
    }

    private sealed class StubHttpHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;

        public StubHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
        {
            this._responder = responder;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return Task.FromResult(this._responder(request));
        }
    }
}
