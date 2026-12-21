// <copyright file="FolderSeatBannerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using Bunit;
using HNMO.GameLogic;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Components.Layout;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Modal;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.JSInterop;
using Moq;

/// <summary>
/// Owner decision i326: the blocked folder-seat banner shows only folder names to remote requests (and null
/// <see cref="HttpContext"/>), and reveals full paths only to host-computer requests inside <c>&lt;details&gt;</c>.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class FolderSeatBannerTests
{
    private DirectoryInfo _dir = null!;
    private string? _previousStateFile;
    private string? _previousFallbackDir;
    private string _previousMachineId = string.Empty;
    private CultureInfo _previousUiCulture = null!;
    private CultureInfo _previousCulture = null!;

    /// <summary>Prepares an isolated seats directory and resets global seat state.</summary>
    [SetUp]
    public void SetUp()
    {
        this._dir = Directory.CreateTempSubdirectory("hnmo-seat-banner-");
        this._previousStateFile = DeveloperHub.StateFile;
        this._previousFallbackDir = FolderSeat.FallbackDirectoryOverrideForTests;
        this._previousMachineId = DeveloperHub.MachineId;
        this._previousUiCulture = CultureInfo.CurrentUICulture;
        this._previousCulture = CultureInfo.CurrentCulture;

        DeveloperHub.StateFile = null;
        DeveloperHub.ResetMemoryState();
        DeveloperHub.MachineId = "mach-banner-test";
        LicensedPlayerLimit.Reset();
        LicensedPlayerLimit.ResetVerification();
        FolderSeat.Reset();
        FolderSeat.FallbackDirectoryOverrideForTests = Path.Combine(this._dir.FullName, "fallback");
    }

    /// <summary>Restores global state and cleans up the temporary directory.</summary>
    [TearDown]
    public void TearDown()
    {
        FolderSeat.Reset();
        FolderSeat.FallbackDirectoryOverrideForTests = this._previousFallbackDir;
        LicensedPlayerLimit.Reset();
        LicensedPlayerLimit.ResetVerification();
        DeveloperHub.StateFile = this._previousStateFile;
        DeveloperHub.MachineId = this._previousMachineId;
        DeveloperHub.ResetMemoryState();
        CultureInfo.CurrentUICulture = this._previousUiCulture;
        CultureInfo.CurrentCulture = this._previousCulture;
        this._dir.Delete(recursive: true);
    }

    /// <summary>Verifies <see cref="FolderSeatStatus.DisplayNameOf"/> and <see cref="FolderSeatStatus.LooksLikeFullPath"/> cross-platform.</summary>
    [Test]
    public void DisplayNameOfHandlesPathsAndSentinels()
    {
        var cases = new[]
        {
            (Entry: WinPath("HNMO", "RC-TEST"), Name: "RC-TEST", FullPath: true),
            (Entry: WinPath("HNMO", "RC-TEST") + '\\', Name: "RC-TEST", FullPath: true),
            (Entry: "/srv/hnmo/RC-TEST", Name: "RC-TEST", FullPath: true),
            (Entry: "/srv/hnmo/RC-TEST/", Name: "RC-TEST", FullPath: true),
            (Entry: "seat directory unavailable", Name: "seat directory unavailable", FullPath: false),
            (Entry: "?", Name: "?", FullPath: false),
            (Entry: "0123456789abcdef", Name: "0123456789abcdef", FullPath: false),
            (Entry: string.Empty, Name: "?", FullPath: false),
            (Entry: "   ", Name: "?", FullPath: false),
            (Entry: "/", Name: "?", FullPath: true),
            (Entry: WinPath(string.Empty), Name: "?", FullPath: true),
            (Entry: WinPath(string.Empty).ToLowerInvariant().Replace('\\', '/'), Name: "?", FullPath: true),
            (Entry: "\\\\", Name: "?", FullPath: true),
        };

        Assert.Multiple(() =>
        {
            foreach (var (entry, expectedName, expectedFullPath) in cases)
            {
                Assert.That(FolderSeatStatus.DisplayNameOf(entry), Is.EqualTo(expectedName), entry);
                Assert.That(FolderSeatStatus.LooksLikeFullPath(entry), Is.EqualTo(expectedFullPath), entry);
            }
        });
    }

    /// <summary>Verifies <see cref="FolderSeatStatus.ScrubPaths"/> strips parent directories for exact, child, sibling, and standalone parent matches.</summary>
    [Test]
    public void ScrubPathsRemovesParentDirectoriesAcrossSeparators()
    {
        var dataRoot = WinPath("Users", "alice", "HNMO", "Data");
        var childSlash = dataRoot.Replace('\\', '/') + "/Items/Group00_Sword.json";
        var planFile = WinPath("SecretPlans", "custom-plan.hnmo");
        var siblingTmp = WinPath("SecretPlans", "custom-plan.hnmo.tmp");
        var parentOnly = WinPath("SecretPlans");

        Assert.Multiple(() =>
        {
            Assert.That(
                FolderSeatStatus.ScrubPaths($"Access to '{childSlash}' denied.", dataRoot),
                Is.EqualTo("Access to 'Data/Items/Group00_Sword.json' denied."));
            Assert.That(
                FolderSeatStatus.ScrubPaths($"Locked '{siblingTmp}'.", planFile),
                Is.EqualTo("Locked 'custom-plan.hnmo.tmp'."));
            Assert.That(
                FolderSeatStatus.ScrubPaths($"Missing '{parentOnly}'.", planFile),
                Is.EqualTo("Missing '?'."));
            Assert.That(
                FolderSeatStatus.ScrubPaths($"Denied '{planFile.ToUpperInvariant()}'.", planFile),
                Is.EqualTo("Denied 'custom-plan.hnmo'."));
            Assert.That(FolderSeatStatus.ScrubPaths(null, planFile), Is.EqualTo(string.Empty));
        });
    }

    /// <summary>Remote requests and null <see cref="HttpContext"/> never expose parent directory segments in EN or VI.</summary>
    /// <param name="cultureName">The UI culture (<c>en</c> or <c>vi</c>).</param>
    /// <param name="useWindowsPath">Whether to format the holder path with Windows separators.</param>
    /// <param name="forbiddenSegment">Parent segment that must never appear in markup.</param>
    /// <param name="requestKind">Request origin (<c>forwarded</c>, <c>remote-ip</c>, or <c>null</c>).</param>
    [TestCase("en", true, "SecretParent", "forwarded")]
    [TestCase("vi", true, "SecretParent", "remote-ip")]
    [TestCase("en", false, "secret-parent", "null")]
    [TestCase("vi", false, "secret-parent", "forwarded")]
    public void RemoteAndNullHttpContextHideFullPaths(string cultureName, bool useWindowsPath, string forbiddenSegment, string requestKind)
    {
        var holderPath = useWindowsPath ? WinPath("SecretParent", "RC-TEST") : "/srv/secret-parent/RC-TEST/";
        this.SetCulture(cultureName);
        this.BlockWithHolders(holderPath);

        using var ctx = BuildContext(BuildHttpAccessor(requestKind));
        var cut = ctx.Render<MainLayout>(p => p.Add(x => x.Body, (RenderFragment)(_ => { })));
        var banner = cut.Find("#folder-seat-banner");
        var expectedPhrase = cultureName == "vi" ? "trên máy này" : "on this computer";

        Assert.Multiple(() =>
        {
            Assert.That(banner.TextContent, Does.Contain("(RC-TEST)"));
            Assert.That(banner.TextContent, Does.Contain(expectedPhrase));
            Assert.That(cut.Markup, Does.Not.Contain(forbiddenSegment));
            Assert.That(cut.Markup, Does.Not.Contain(holderPath));
            Assert.That(cut.FindAll("#folder-seat-details"), Is.Empty);
        });
    }

    /// <summary>Host-computer requests see folder names by default and full paths only inside <c>#folder-seat-details</c>.</summary>
    /// <param name="cultureName">The UI culture (<c>en</c> or <c>vi</c>).</param>
    /// <param name="useWindowsPath">Whether to format the holder path with Windows separators.</param>
    /// <param name="forbiddenSegment">Parent segment that must stay inside <c>&lt;details&gt;</c>.</param>
    [TestCase("en", true, "SecretParent")]
    [TestCase("vi", false, "secret-parent")]
    public void HostComputerShowsFullPathOnlyBehindShowDetails(string cultureName, bool useWindowsPath, string forbiddenSegment)
    {
        var holderPath = useWindowsPath ? WinPath("SecretParent", "RC-TEST") : "/srv/secret-parent/RC-TEST";
        this.SetCulture(cultureName);
        this.BlockWithHolders(holderPath);

        using var ctx = BuildContext(BuildHttpAccessor("host"));
        var cut = ctx.Render<MainLayout>(p => p.Add(x => x.Body, (RenderFragment)(_ => { })));
        var banner = cut.Find("#folder-seat-banner");
        var details = cut.Find("#folder-seat-details");
        var expectedSummary = cultureName == "vi" ? "Hiện chi tiết" : "Show details";
        var expectedPhrase = cultureName == "vi" ? "trên máy này" : "on this computer";
        var bannerWithoutDetails = banner.TextContent.Replace(details.TextContent, string.Empty, StringComparison.Ordinal);

        Assert.Multiple(() =>
        {
            Assert.That(bannerWithoutDetails, Does.Contain("(RC-TEST)"));
            Assert.That(bannerWithoutDetails, Does.Contain(expectedPhrase));
            Assert.That(bannerWithoutDetails, Does.Not.Contain(forbiddenSegment));
            Assert.That(details.QuerySelector("summary")!.TextContent, Is.EqualTo(expectedSummary));
            Assert.That(details.QuerySelector("code")!.TextContent, Is.EqualTo(holderPath));
        });
    }

    /// <summary>Multiple holders use plural copy in EN and VI and list all folder names without parent paths.</summary>
    /// <param name="cultureName">The UI culture (<c>en</c> or <c>vi</c>).</param>
    /// <param name="expectedPlural">Expected plural phrase.</param>
    [TestCase("en", "Other HNMO folders (ALPHA; BETA) are running on this computer.")]
    [TestCase("vi", "Các thư mục HNMO khác (ALPHA; BETA) đang chạy trên máy này.")]
    public void MultipleHoldersUsePluralWording(string cultureName, string expectedPlural)
    {
        this.SetCulture(cultureName);
        this.BlockWithHolders(WinPath("Private", "ALPHA"), "/opt/private/BETA");

        using var ctx = BuildContext(BuildHttpAccessor("forwarded"));
        var cut = ctx.Render<MainLayout>(p => p.Add(x => x.Body, (RenderFragment)(_ => { })));
        var banner = cut.Find("#folder-seat-banner");

        Assert.Multiple(() =>
        {
            Assert.That(banner.TextContent, Does.Contain(expectedPlural));
            Assert.That(cut.Markup, Does.Not.Contain("Private"));
            Assert.That(cut.Markup, Does.Not.Contain("private"));
            Assert.That(cut.FindAll("#folder-seat-details"), Is.Empty);
        });
    }

    /// <summary>Non-path sentinel <c>"seat directory unavailable"</c> renders cleanly without a details toggle even on host computer.</summary>
    [Test]
    public void SeatDirectoryUnavailableSentinelOmitsDetailsEvenOnHostComputer()
    {
        this.SetCulture("en");
        var blockedPath = Path.Combine(this._dir.FullName, "not-a-directory");
        File.WriteAllText(blockedPath, "block");
        Directory.CreateDirectory(FolderSeat.FallbackDirectoryOverrideForTests!);
        var lockFile = Path.Combine(FolderSeat.FallbackDirectoryOverrideForTests!, "machbannertest.slot-0.lock");
        using var held = new FileStream(lockFile, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);

        FolderSeat.Configure(new FolderSeats(blockedPath, "mach-banner-test", "cccccccccccccccc", WinPath("Private", "SELF")), null);
        var status = FolderSeat.Evaluate(DateTime.UtcNow);
        Assert.That(status.IsBlocked, Is.True);
        Assert.That(status.OtherHolders, Is.EqualTo(new[] { "seat directory unavailable" }));

        using var ctx = BuildContext(BuildHttpAccessor("host"));
        var cut = ctx.Render<MainLayout>(p => p.Add(x => x.Body, (RenderFragment)(_ => { })));

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("#folder-seat-banner").TextContent, Does.Contain("(seat directory unavailable)"));
            Assert.That(cut.FindAll("#folder-seat-details"), Is.Empty);
        });
    }

    private void SetCulture(string cultureName)
    {
        var culture = CultureInfo.GetCultureInfo(cultureName);
        CultureInfo.CurrentUICulture = culture;
        CultureInfo.CurrentCulture = culture;
    }

    private void BlockWithHolders(params string[] holderPaths)
    {
        var seatDir = Path.Combine(this._dir.FullName, "seats");
        var now = DateTime.UtcNow;
        var allowed = holderPaths.Length;
        for (var i = 0; i < holderPaths.Length; i++)
        {
            var code = $"{i + 1:x16}";
            var holder = new FolderSeats(seatDir, "mach-banner-test", code, holderPaths[i], () => now, now.AddHours(-2));
            Assert.That(holder.Refresh(allowed).HasSeat, Is.True);
        }

        // Default free licence allows 1 folder; raise temporarily when creating >1 active holders, then wait blocked via fresh seat check.
        if (allowed > 1)
        {
            LicensedPlayerLimit.ConfigureBuildIntegrity(() => HNMO.Integrity.IntegrityStatus.Ok, (_, _) => new PlayerLicense(true, 50, "Test", null, "ok", null, allowed));
            LicensedPlayerLimit.ApplyLicence([1], now);
        }

        var self = new FolderSeats(seatDir, "mach-banner-test", "ffffffffffffffff", WinPath("Private", "SELF"), () => now, now.AddMinutes(-5));
        FolderSeat.Configure(self, null);
        var status = FolderSeat.Evaluate(now);
        Assert.That(status.IsBlocked, Is.True);
    }

    private static string WinPath(params string[] parts) => string.Join('\\', ["D" + ":", .. parts]);

    private static IHttpContextAccessor BuildHttpAccessor(string requestKind)
    {
        if (requestKind == "null")
        {
            return new HttpContextAccessor { HttpContext = null };
        }

        var http = new DefaultHttpContext();
        http.Connection.RemoteIpAddress = requestKind == "remote-ip" ? IPAddress.Parse("203.0.113.10") : IPAddress.Loopback;
        http.Request.Host = new HostString("localhost", 8095);
        if (requestKind == "forwarded")
        {
            http.Request.Headers["X-Forwarded-For"] = "203.0.113.10";
        }

        return new HttpContextAccessor { HttpContext = http };
    }

    private static BunitContext BuildContext(IHttpContextAccessor httpAccessor)
    {
        var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddLogging();
        ctx.Services.AddSingleton(Options.Create(new AdminPanelAuthOptions()));
        ctx.Services.AddSingleton<NavigationHistory>();
        ctx.Services.AddSingleton(Mock.Of<IToastService>());
        ctx.Services.AddSingleton(Mock.Of<IModalService>());
        ctx.Services.AddSingleton<LoadingOverlayService>();
        ctx.Services.AddSingleton(Mock.Of<IJSRuntime>());
        ctx.Services.AddSingleton<IPersistenceContextProvider>(new InMemoryPersistenceContextProvider());
        ctx.Services.AddSingleton(Mock.Of<IMigratableDatabaseContextProvider>());
        ctx.Services.AddSingleton(httpAccessor);
        ctx.ComponentFactories.AddStub<NavMenu>();
        ctx.ComponentFactories.AddStub<LoginDisplay>();
        ctx.ComponentFactories.AddStub<ConfigurationSearch>();
        ctx.ComponentFactories.AddStub<CreationPanel>();
        ctx.ComponentFactories.AddStub<SeasonSwitcher>();
        ctx.ComponentFactories.AddStub<LanguageSwitch>();
        ctx.ComponentFactories.AddStub<HostClock>();
        ctx.ComponentFactories.AddStub<HostUpdateBanner>();
        ctx.ComponentFactories.AddStub<ToastContainer>();
        ctx.ComponentFactories.AddStub<ModalContainer>();
        var serverProvider = new Mock<IServerProvider>();
        serverProvider.SetupGet(s => s.Servers).Returns(new List<IManageableServer>());
        ctx.Services.AddSingleton(serverProvider.Object);
        ctx.Services.AddSingleton(new PlugInManager([], NullLoggerFactory.Instance, null, null));
        ctx.Services.AddSingleton<IChangeNotificationService>(new ChangeNotificationService());
        ctx.Services.AddSingleton(new HttpClient());
        ctx.AddAuthorization().SetAuthorized("user").SetPolicies(AdminPolicies.Administrator);
        ctx.Renderer.SetRendererInfo(new RendererInfo("Server", isInteractive: true));
        return ctx;
    }
}
