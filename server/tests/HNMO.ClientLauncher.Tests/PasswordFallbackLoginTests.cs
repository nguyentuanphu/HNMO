// <copyright file="PasswordFallbackLoginTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Tests;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using HNMO.ClientLauncher;
using NUnit.Framework;

/// <summary>
/// Tests for the inline password fallback panel (<c>i501</c>): visibility across language switches,
/// show/hide password toggle, Enter key handling, website sign-in + desktop-ticket launch, and error messages.
/// </summary>
[TestFixture]
[Apartment(ApartmentState.STA)]
public sealed class PasswordFallbackLoginTests
{
    private string _tempDir = string.Empty;

    /// <summary>Creates a per-test temp folder for launcher storage isolation.</summary>
    [SetUp]
    public void SetUp()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-i501-{Guid.NewGuid():N}");
        Directory.CreateDirectory(this._tempDir);
    }

    /// <summary>Cleans up the per-test temp folder.</summary>
    [TearDown]
    public void TearDown()
    {
        try
        {
            if (Directory.Exists(this._tempDir))
            {
                Directory.Delete(this._tempDir, recursive: true);
            }
        }
        catch (IOException)
        {
            // Ignore transient file locks during teardown.
        }
    }

    /// <summary>
    /// Verifies that changing language while the password panel is closed or open keeps every inner
    /// field and button visible with non-zero height, and verifies show/hide password toggle.
    /// </summary>
    [Test]
    public void SetLanguage_WhileClosedOrOpen_KeepsPasswordFieldsVisibleWithNonZeroHeight()
    {
        using var form = this.CreateForm();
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

            // Closed -> change language to VI -> open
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

            // Open -> change language to EN
            form.SetLanguage("en");
            Application.DoEvents();
            Assert.That(form.IsPasswordRowVisible, Is.True);
            Assert.That(userBox.Visible && userBox.Height > 0, Is.True);
            Assert.That(passBox.Visible && passBox.Height > 0, Is.True);
            Assert.That(showBtn.Visible && showBtn.Height > 0, Is.True);
            Assert.That(signInBtn.Visible && signInBtn.Height > 0, Is.True);
            Assert.That(showBtn.Text, Is.EqualTo(LauncherLocalization.Get("ShowPassword", "en")));
            Assert.That(signInBtn.Text, Is.EqualTo(LauncherLocalization.Get("SignInAndPlay", "en")));

            // Toggle show/hide password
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
    /// Verifies that Enter in the password field signs in via <c>/portal/session</c> and
    /// <c>/portal/desktop-ticket</c> and launches the game with a one-time ticket and no password in arguments.
    /// </summary>
    /// <returns>The async test task.</returns>
    [Test]
    public async Task EnterInPasswordField_SignsInWithWebsiteTicket_WithoutPasswordInArgs()
    {
        var requests = new List<(string Path, string? Cookie, string Body)>();
        var handler = new StubHttpHandler(req =>
        {
            var body = req.Content is null ? string.Empty : req.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            var cookie = req.Headers.TryGetValues("Cookie", out var c) ? string.Join("; ", c) : null;
            requests.Add((req.RequestUri!.AbsolutePath, cookie, body));

            if (req.RequestUri.AbsolutePath == "/portal/session")
            {
                var resp = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"loginName\":\"hero1\"}", Encoding.UTF8, "application/json"),
                };
                resp.Headers.Add("Set-Cookie", "hnmo_session=abc123; Path=/; HttpOnly");
                return resp;
            }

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
        using var form = this.CreateForm(http);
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
            Assert.That(
                requests.Where(r => r.Path.StartsWith("/portal/", StringComparison.Ordinal)).Select(r => r.Path),
                Is.EqualTo(new[]
                {
                    "/portal/session",
                    "/portal/desktop-ticket",
                    "/portal/desktop-ticket/redeem",
                }));
            var ticketReq = requests.Single(r => r.Path == "/portal/desktop-ticket");
            Assert.That(ticketReq.Cookie, Is.EqualTo("hnmo_session=abc123"));
            Assert.That(launchedTicket, Does.Not.Contain("SecretPass!99"));
        }
        finally
        {
            form.Close();
        }
    }

    /// <summary>
    /// Verifies clear single-sentence error messages for wrong password, two-step sign-in,
    /// too many attempts, and missing website URL.
    /// </summary>
    /// <param name="statusCode">Simulated HTTP status code.</param>
    /// <param name="responseBody">Simulated JSON error body.</param>
    /// <param name="expectedKey">Expected localization key.</param>
    /// <returns>The async test task.</returns>
    [TestCase(HttpStatusCode.Unauthorized, "{}", "PasswordLoginWrongCredentials")]
    [TestCase(HttpStatusCode.Forbidden, "{\"error\":\"two_factor\"}", "PasswordLoginTwoStepRequired")]
    [TestCase(HttpStatusCode.TooManyRequests, "{}", "PasswordLoginTooManyTries")]
    public async Task SignInWithPassword_ErrorResponses_ShowPlainLocalizedSentence(
        HttpStatusCode statusCode,
        string responseBody,
        string expectedKey)
    {
        var handler = new StubHttpHandler(_ => new HttpResponseMessage(statusCode)
        {
            Content = new StringContent(responseBody, Encoding.UTF8, "application/json"),
        });

        using var http = new HttpClient(handler);
        using var form = this.CreateForm(http);
        var server = CreateFakeServer("https://play.example.test");

        form.Show();
        try
        {
            form.SetLanguage("vi");
            form.ApplyHostServerBrandForTests(server);
            GetField<TextBox>(form, "_usernameTextBox").Text = "hero1";
            GetField<TextBox>(form, "_passwordTextBox").Text = "SecretPass!99";

            await form.SignInWithPasswordAndPlayAsync(server).ConfigureAwait(true);

            Assert.That(form.LastDialogMessageForTests, Is.EqualTo(LauncherLocalization.Get(expectedKey, "vi")));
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
        using var form = this.CreateForm();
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

            Assert.That(launched, Is.True, $"cta={form.CurrentPrimaryCta}, msg={form.LastDialogMessageForTests}");
            Assert.That(launchedUser, Is.Null);
            Assert.That(launchedTicket, Is.Null);
        }
        finally
        {
            form.Close();
        }
    }

    /// <summary>
    /// Captures after-fix screenshots in EN, VI, narrow window, 200% scale, and all five brand colours.
    /// </summary>
    [Test]
    public void CaptureAfterScreenshots_EnViNarrow200ScaleAndAllFiveColours()
    {
        var dir = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..", "..", "screenshots", "i501"));
        Directory.CreateDirectory(dir);

        var palettes = new (string Name, string? Accent, string? Bg, string? Panel, string? Text)[]
        {
            ("default", null, null, null, null),
            ("crimson", "#D94A4A", "#161012", "#22171A", "#F4ECEE"),
            ("ocean", "#38BDF8", "#0F172A", "#1E293B", "#E2E8F0"),
            ("emerald", "#34D399", "#0D1A15", "#152921", "#E6F4EE"),
            ("ivory", "#B45309", "#F5F2EB", "#FFFFFF", "#1F2937"),
        };

        foreach (var p in palettes)
        {
            using var form = this.CreateForm();
            form.Show();
            try
            {
                var srv = CreateFakeServer("https://play.example.test", p.Accent, p.Bg, p.Panel, p.Text);
                form.ApplyHostServerBrandForTests(srv);
                form.SetLanguage("vi");
                GetField<Button>(form, "_usePasswordButton").PerformClick();
                GetField<TextBox>(form, "_usernameTextBox").Text = "hero01";
                GetField<TextBox>(form, "_passwordTextBox").Text = "••••••••";
                Application.DoEvents();
                SaveFormScreenshot(form, Path.Combine(dir, $"after-color-{p.Name}-vi.png"));
            }
            finally
            {
                form.Close();
            }
        }

        // EN open, narrow window, and 200% scale simulation
        using (var form = this.CreateForm())
        {
            form.Show();
            try
            {
                var usePwdBtn = GetField<Button>(form, "_usePasswordButton");
                form.SetLanguage("en");
                usePwdBtn.PerformClick();
                Application.DoEvents();
                SaveFormScreenshot(form, Path.Combine(dir, "after-open-en.png"));

                form.Size = new Size(780, 620);
                Application.DoEvents();
                SaveFormScreenshot(form, Path.Combine(dir, "after-narrow-en.png"));

                form.Scale(new SizeF(2f, 2f));
                Application.DoEvents();
                SaveFormScreenshot(form, Path.Combine(dir, "after-scale200-en.png"));
            }
            finally
            {
                form.Close();
            }
        }
    }

    private MainForm CreateForm(HttpClient? httpClient = null)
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
