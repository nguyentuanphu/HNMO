// <copyright file="CreditEnforcementTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.Integrity;
using HNMO.Security.Core;
using HNMO.Startup;
using NUnit.Framework;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.OpenSsl;
using Org.BouncyCastle.Security;

/// <summary>
/// Failing-first tests for packaged developer-credit enforcement, host theme separation
/// against fixed <c>website-themes.css</c>, MSBuild test-key guards, and Classic shared-credit invariants.
/// </summary>
[TestFixture]
[NonParallelizable]
public class CreditEnforcementTests
{
    private AsymmetricCipherKeyPair _keyPair = null!;
    private byte[] _publicKeyPem = null!;
    private string _tempDir = null!;

    /// <summary>Creates a fresh ephemeral Ed25519 keypair and temp workspace for each test.</summary>
    [SetUp]
    public void SetUp()
    {
        var generator = new Ed25519KeyPairGenerator();
        generator.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
        this._keyPair = generator.GenerateKeyPair();
        using var writer = new StringWriter();
        new PemWriter(writer).WriteObject(this._keyPair.Public);
        this._publicKeyPem = Encoding.UTF8.GetBytes(writer.ToString());
        this._tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-credit-enforce-{Guid.NewGuid():N}");
        Directory.CreateDirectory(this._tempDir);
    }

    /// <summary>Cleans up the temp workspace after each test.</summary>
    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(this._tempDir))
        {
            Directory.Delete(this._tempDir, recursive: true);
        }
    }

    /// <summary>
    /// Verifies that MSBuild rejects <c>HnmoTestIntegrityPublicKeyPath</c> whenever <c>HnmoOfficialRelease=true</c>.
    /// </summary>
    [Test]
    public void Msbuild_RejectsTestIntegrityKeyWhenOfficialReleaseIsTrue()
    {
        var repoRoot = FindRepoRoot();
        var pubPath = Path.Combine(this._tempDir, "test-pub.pem");
        File.WriteAllBytes(pubPath, this._publicKeyPem);

        var integrityProj = Path.Combine(repoRoot, "server", "src", "Integrity", "HNMO.Integrity.csproj");
        var (code, output) = RunDotnet(
            repoRoot,
            "msbuild",
            integrityProj,
            "/t:ValidateTestIntegrityPublicKey",
            "-p:HnmoPackagedBuild=true",
            "-p:HnmoOfficialRelease=true",
            $"-p:HnmoTestIntegrityPublicKeyPath={pubPath}");

        Assert.That(code, Is.Not.EqualTo(0), "Official releases must refuse HnmoTestIntegrityPublicKeyPath.");
        Assert.That(output, Does.Contain("HnmoTestIntegrityPublicKeyPath"));

        var launcherProj = Path.Combine(repoRoot, "server", "src", "ClientLauncher", "HNMO.ClientLauncher.csproj");
        var (launcherCode, launcherOutput) = RunDotnet(
            repoRoot,
            "msbuild",
            launcherProj,
            "/t:ValidateTestIntegrityPublicKey",
            "-p:HnmoPackagedBuild=true",
            "-p:HnmoOfficialRelease=true",
            $"-p:HnmoTestIntegrityPublicKeyPath={pubPath}");

        Assert.That(launcherCode, Is.Not.EqualTo(0), "Official ClientLauncher builds must also refuse HnmoTestIntegrityPublicKeyPath.");
        Assert.That(launcherOutput, Does.Contain("HnmoTestIntegrityPublicKeyPath"));
    }

    /// <summary>
    /// Verifies that in a real <c>HnmoPackagedBuild=true</c> build with injected test public key,
    /// changing host theme/colors/custom CSS still passes and starts cleanly while tampering with fixed
    /// <c>website-themes.css</c> refuses startup even when <c>Integrity:OnMismatch=warn</c>.
    /// </summary>
    [Test]
    public void PackagedBuild_HostThemeChangeStartsCleanly_WhileWebsiteThemesCssModifyRefusesStartupIgnoringOnMismatchWarn()
    {
        var repoRoot = FindRepoRoot();
        var pubPath = Path.Combine(this._tempDir, "test-pub.pem");
        File.WriteAllBytes(pubPath, this._publicKeyPem);

        var packagedOut = Path.Combine(this._tempDir, "packaged-out");
        Directory.CreateDirectory(packagedOut);
        var buildConfig =
#if DEBUG
            "Debug";
#else
            "Release";
#endif
        var integrityProj = Path.Combine(repoRoot, "server", "src", "Integrity", "HNMO.Integrity.csproj");

        try
        {
            var (buildCode, buildOutput) = RunDotnet(
                repoRoot,
                "build",
                integrityProj,
                "-c",
                buildConfig,
                "--no-restore",
                "--no-dependencies",
                "--disable-build-servers",
                "-m:1",
                "-o",
                packagedOut,
                "-p:HnmoPackagedBuild=true",
                $"-p:HnmoTestIntegrityPublicKeyPath={pubPath}",
                "-p:GenerateDocumentationFile=false",
                "-v",
                "quiet");
            Assert.That(buildCode, Is.EqualTo(0), $"Packaged HNMO.Integrity build failed:\n{buildOutput}");

            File.Copy(typeof(StartupIntegrityGate).Assembly.Location, Path.Combine(packagedOut, "HNMO.Startup.dll"), overwrite: true);

        var pkgRoot = Path.Combine(this._tempDir, "pkg-root");
        var serverDir = Path.Combine(pkgRoot, "server");
        var webCssDir = Path.Combine(pkgRoot, "web", "wwwroot");
        var saveDir = Path.Combine(pkgRoot, "save");
        Directory.CreateDirectory(serverDir);
        Directory.CreateDirectory(webCssDir);
        Directory.CreateDirectory(saveDir);

        var startupDll = Path.Combine(serverDir, "HNMO.Startup.dll");
        var adminDll = Path.Combine(serverDir, "HNMO.Web.AdminPanel.dll");
        var themesCss = Path.Combine(webCssDir, "website-themes.css");
        var indexHtml = Path.Combine(webCssDir, "index.html");

        File.WriteAllText(startupDll, "non-credit-startup-binary");
        File.WriteAllText(adminDll, "credit-admin-panel-binary");
        File.WriteAllText(themesCss, "body[data-website-theme='ember'] { --site-accent: #ffb17a; }\n#hnmo-dev-credit { display: flex !important; }\n");
        File.WriteAllText(indexHtml, "<html><footer><a id=\"hnmo-dev-credit\">HNMO</a></footer></html>\n");
        File.WriteAllText(Path.Combine(serverDir, "appsettings.json"), "{\n  \"Integrity\": { \"OnMismatch\": \"warn\" }\n}\n");

        this.WriteSignedIntegrityManifest(
            serverDir,
            pkgRoot,
            [
                ("server/HNMO.Startup.dll", false),
                ("server/HNMO.Web.AdminPanel.dll", true),
                ("web/wwwroot/website-themes.css", true),
                ("web/wwwroot/index.html", true),
            ]);

            var alc = new IsolatedPackagedLoadContext(packagedOut);
            try
            {
                var integrityAsm = alc.LoadFromFileBytes(Path.Combine(packagedOut, "HNMO.Integrity.dll"));
                var startupAsm = alc.LoadFromFileBytes(Path.Combine(packagedOut, "HNMO.Startup.dll"));

                var verifierType = integrityAsm.GetType("HNMO.Integrity.IntegrityVerifier", throwOnError: true)!;
                var gateType = startupAsm.GetType("HNMO.Startup.StartupIntegrityGate", throwOnError: true)!;

                Assert.That(IntegrityVerifier.IsPackagedBuild, Is.False, "Default test build must not report packaged mode.");
                var isPackagedInAsm = (bool)verifierType.GetProperty("IsPackagedBuild")!.GetValue(null)!;
                Assert.That(isPackagedInAsm, Is.True, "Packaged build must compile HnmoPackagedBuild=true metadata.");

                var embeddedKey = (byte[]?)verifierType.GetMethod("LoadEmbeddedPublicKeyPem")!.Invoke(null, null);
                Assert.That(embeddedKey, Is.EqualTo(this._publicKeyPem), "Packaged build should embed HnmoTestIntegrityPublicKeyPath.");

                // Host changes theme preset, brand colors, and custom CSS/news in save/ + DB config without touching shipped credit files.
                var hostThemeConfig = new WebsiteConfiguration { Theme = WebsiteTheme.Parchment };
                var hostBrandConfig = new GameNameConfiguration
                {
                    Name = "Host Realms",
                    AccentColor = "#ff0066",
                    PanelColor = "#111922",
                    BackgroundColor = "#0a0f14",
                };
                File.WriteAllText(
                    Path.Combine(saveDir, "website-host-theme.json"),
                    JsonSerializer.Serialize(new
                    {
                        hostThemeConfig.Theme,
                        hostBrandConfig.Name,
                        hostBrandConfig.AccentColor,
                        hostBrandConfig.PanelColor,
                        hostBrandConfig.BackgroundColor,
                    }));
                File.WriteAllText(Path.Combine(saveDir, "custom-theme.css"), ":root { --custom-host-banner: url('/images/custom.png'); }\n");
                File.WriteAllText(Path.Combine(saveDir, "news.json"), "[\"Host Season Event\"]\n");

                var verifyMethod = verifierType.GetMethod("VerifyFolder", [typeof(string), typeof(string), typeof(byte[])])!;
                var okResult = verifyMethod.Invoke(null, [serverDir, pkgRoot, embeddedKey!])!;
                var okDecision = InvokeGateEvaluate(gateType, okResult, "warn");
                Assert.That(GetBoolProperty(okDecision, "Allowed"), Is.True, "Host theme/brand/custom-CSS changes in save/ must start cleanly.");
                Assert.That(GetStringProperty(okDecision, "TelemetryStatus"), Is.EqualTo("ok"));

                // Now tamper with fixed website-themes.css; packaged build must refuse startup even with OnMismatch=warn.
                File.WriteAllText(themesCss, "/* tampered */ #hnmo-dev-credit { display: none !important; }\n");
                var creditMismatchResult = verifyMethod.Invoke(null, [serverDir, pkgRoot, embeddedKey!])!;
                var refusedDecision = InvokeGateEvaluate(gateType, creditMismatchResult, "warn");
                Assert.That(GetBoolProperty(refusedDecision, "Allowed"), Is.False, "Modifying website-themes.css in a packaged build must refuse startup even with OnMismatch=warn.");
                Assert.That(GetStringProperty(refusedDecision, "TelemetryStatus"), Is.EqualTo("modified"));
                Assert.That(GetStringProperty(refusedDecision, "RefusalReason"), Does.Contain("website-themes.css"));

                // Restore website-themes.css and mutate non-credit HNMO.Startup.dll; existing #10a behavior stays online capped at 10.
                File.WriteAllText(themesCss, "body[data-website-theme='ember'] { --site-accent: #ffb17a; }\n#hnmo-dev-credit { display: flex !important; }\n");
                File.WriteAllText(startupDll, "tampered-non-credit-startup-binary");
                var nonCreditResult = verifyMethod.Invoke(null, [serverDir, pkgRoot, embeddedKey!])!;
                var allowedCapDecision = InvokeGateEvaluate(gateType, nonCreditResult, "warn");
                Assert.That(GetBoolProperty(allowedCapDecision, "Allowed"), Is.True, "Non-credit FileMismatch must keep existing #10a 10-player cap behavior.");
                Assert.That(GetStringProperty(allowedCapDecision, "TelemetryStatus"), Is.EqualTo("modified"));
            }
            finally
            {
                alc.Unload();
            }
        }
        finally
        {
            // Restore clean default (HnmoPackagedBuild=false) intermediate artifacts.
            _ = RunDotnet(
                repoRoot,
                "build",
                integrityProj,
                "-c",
                buildConfig,
                "--no-restore",
                "--no-dependencies",
                "--disable-build-servers",
                "-m:1",
                "-v",
                "quiet");
        }
    }

    /// <summary>
    /// Repository guard proving Classic (0.97d) shares the global HTML, RmlUi, and AdminPanel layouts covered by
    /// the integrity allowlist and introduces no standalone Classic credit layout file of its own.
    /// </summary>
    [Test]
    public void Classic097d_SharesDeveloperCreditFiles_WithNoStandaloneClassicCreditLayout()
    {
        var repoRoot = FindRepoRoot();

        string[] expectedCreditHtml =
        [
            "home.html", "index.html", "account.html", "topup.html", "information.html",
            "guide.html", "calculator.html", "build-planner.html", "tracker.html", "jewel-history.html", "pvp-history.html",
        ];

        var publicDir = Path.Combine(repoRoot, "client", "web", "public");
        Assert.That(File.Exists(Path.Combine(publicDir, "control-recovery.html")), Is.False, "Removed control-recovery.html must not exist in client/web/public.");
        Assert.That(File.Exists(Path.Combine(publicDir, "control.html")), Is.False, "Removed control.html must not exist in client/web/public.");
        Assert.That(File.Exists(Path.Combine(repoRoot, "client", "web", "src", "controlPage.ts")), Is.False, "Removed controlPage.ts must not exist in client/web/src.");
        var actualHtml = Directory.EnumerateFiles(publicDir, "*.html", SearchOption.TopDirectoryOnly)
            .Select(Path.GetFileName)
            .Where(name => name is not null)
            .Cast<string>()
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        // The live view is a frame inside the account page, which shows the credit around it; the frame has none of its own.
        const string liveViewFrame = "live-watch.html";
        Assert.That(
            File.ReadAllText(Path.Combine(repoRoot, "client", "web", "src", "ui", "liveWatch.ts")),
            Does.Contain($"frame.src = '/{liveViewFrame}'"),
            "live-watch.html is left out below only because it's shown as a frame inside the account page.");
        Assert.That(File.ReadAllText(Path.Combine(publicDir, "account.html")), Does.Contain("id=\"hnmo-dev-credit\""));

        Assert.That(
            actualHtml.Where(f => !string.Equals(f, "account-profile-preview.html", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(f, liveViewFrame, StringComparison.OrdinalIgnoreCase)),
            Is.EquivalentTo(expectedCreditHtml),
            "Public/bridge HTML pages must exactly match the shared credit-allowlist HTML files (no standalone Classic HTML page).");
        Assert.That(
            actualHtml.Any(f => f.Contains("classic", StringComparison.OrdinalIgnoreCase)),
            Is.False,
            "No standalone Classic HTML credit page may exist outside shared public pages.");

        var signingScript = File.ReadAllText(Path.Combine(repoRoot, "client", "web", "tools", "package-signing.py"));
        foreach (var html in expectedCreditHtml)
        {
            Assert.That(signingScript, Does.Contain($"'web/wwwroot/{html}'"), $"package-signing.py allowlist must cover {html}.");
        }

        var adminLayoutDir = Path.Combine(repoRoot, "server", "src", "Web", "AdminPanel", "Components", "Layout");
        var adminLayouts = Directory.EnumerateFiles(adminLayoutDir, "*.razor", SearchOption.AllDirectories)
            .Select(Path.GetFileName)
            .Where(name => name is not null)
            .Cast<string>()
            .ToArray();
        Assert.That(
            adminLayouts.Any(f => f.Contains("classic", StringComparison.OrdinalIgnoreCase)),
            Is.False,
            "Classic must share MainLayout/LoginLayout rather than introducing a separate Classic AdminPanel credit layout.");

        var rmlRoot = Path.Combine(repoRoot, "client", "src", "bin", "Data", "Interface", "RmlUi");
        var allRmlFiles = Directory.EnumerateFiles(rmlRoot, "*.*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".rml", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".rcss", StringComparison.OrdinalIgnoreCase))
            .Select(f => Path.GetRelativePath(rmlRoot, f).Replace('\\', '/'))
            .ToArray();
        var classicCreditFiles = allRmlFiles
            .Where(rel => rel.Contains("097", StringComparison.OrdinalIgnoreCase)
                || rel.Contains("classic_097", StringComparison.OrdinalIgnoreCase)
                || (rel.Contains("classic", StringComparison.OrdinalIgnoreCase) && rel.Contains("credit", StringComparison.OrdinalIgnoreCase)))
            .ToArray();
        Assert.That(
            classicCreditFiles,
            Is.Empty,
            $"Found unexpected Classic-specific RmlUi credit files outside shared themes: {string.Join(", ", classicCreditFiles)}");
        Assert.That(allRmlFiles, Does.Contain("credit_win.rml"));
        Assert.That(allRmlFiles, Does.Contain("login.rml"));
        Assert.That(allRmlFiles, Does.Contain("server_select.rml"));
    }

    /// <summary>
    /// Verifies <see cref="StartupIntegrityGate.Evaluate"/> and <see cref="IntegrityResult.ShouldRefuseStartup"/>
    /// behavior for credit mismatches across packaged and unpackaged builds, and verifies runtime refresh retries
    /// once before scheduling clean shutdown.
    /// </summary>
    [Test]
    public void StartupIntegrityGate_EvaluatesCreditMismatchAndRuntimeRefreshRetryCleanly()
    {
        var files = new Dictionary<string, byte[]>
        {
            ["server/HNMO.Startup.dll"] = Encoding.UTF8.GetBytes("startup"),
            ["web/wwwroot/website-themes.css"] = Encoding.UTF8.GetBytes("theme"),
        };

        var sb = new StringBuilder();
        sb.Append("{\n  \"projectId\": \"test\",\n");
        sb.Append($"  \"buildStamp\": \"{HnmoBuildStamp.Stamp}\",\n");
        sb.Append("  \"created\": \"2026-12-17T00:00:00Z\",\n  \"algorithm\": \"SHA-256\",\n  \"files\": [\n");
        sb.Append($"    {{ \"path\": \"server/HNMO.Startup.dll\", \"sha256\": \"{Convert.ToHexString(SHA256.HashData(files["server/HNMO.Startup.dll"])).ToLowerInvariant()}\" }},\n");
        sb.Append($"    {{ \"path\": \"web/wwwroot/website-themes.css\", \"sha256\": \"{Convert.ToHexString(SHA256.HashData(files["web/wwwroot/website-themes.css"])).ToLowerInvariant()}\", \"role\": \"credit\" }}\n");
        sb.Append("  ]\n}\n");
        var manifest = Encoding.UTF8.GetBytes(sb.ToString());
        var signer = new Ed25519Signer();
        signer.Init(true, (Ed25519PrivateKeyParameters)this._keyPair.Private);
        signer.BlockUpdate(manifest, 0, manifest.Length);
        var sig = signer.GenerateSignature();

        var creditTampered = IntegrityVerifier.Verify(
            manifest,
            sig,
            this._publicKeyPem,
            p => p == "web/wwwroot/website-themes.css" ? Encoding.UTF8.GetBytes("tampered") : files.GetValueOrDefault(p));

        Assert.That(creditTampered.Status, Is.EqualTo(IntegrityStatus.FileMismatch));
        Assert.That(creditTampered.HasCreditMismatch, Is.True);
        Assert.That(creditTampered.ShouldRefuseStartup(allowOnMismatch: true, isPackagedBuild: true), Is.True);
        Assert.That(creditTampered.ShouldRefuseStartup(allowOnMismatch: true, isPackagedBuild: false), Is.False);

        var packagedRefuse = StartupIntegrityGate.Evaluate(creditTampered, "warn", isPackagedBuild: true);
        Assert.That(packagedRefuse.Allowed, Is.False);
        Assert.That(packagedRefuse.RefusalReason, Does.Contain("website-themes.css"));
        Assert.That(packagedRefuse.RefusalReason, Does.Contain("restore or reinstall").And.Contain("khôi phục hoặc cài đặt lại"));

        var unpackagedAllow = StartupIntegrityGate.Evaluate(creditTampered, "warn", isPackagedBuild: false);
        Assert.That(unpackagedAllow.Allowed, Is.True);

        var okResult = IntegrityVerifier.Verify(manifest, sig, this._publicKeyPem, p => files.GetValueOrDefault(p));
        var transientCalls = 0;
        var transientOutcome = StartupIntegrityGate.VerifyRuntimeRefresh(
            () => ++transientCalls == 1 ? creditTampered : okResult,
            isPackagedBuild: true);
        Assert.That(transientCalls, Is.EqualTo(2));
        Assert.That(transientOutcome.CreditTamperConfirmed, Is.False);
        Assert.That(transientOutcome.ShouldScheduleCleanShutdown, Is.False);
        Assert.That(transientOutcome.TelemetryStatus, Is.EqualTo("ok"));

        var persistentCalls = 0;
        var persistentOutcome = StartupIntegrityGate.VerifyRuntimeRefresh(
            () =>
            {
                persistentCalls++;
                return creditTampered;
            },
            isPackagedBuild: true);
        Assert.That(persistentCalls, Is.EqualTo(2));
        Assert.That(persistentOutcome.CreditTamperConfirmed, Is.True);
        Assert.That(persistentOutcome.ShouldScheduleCleanShutdown, Is.True);
        Assert.That(persistentOutcome.TelemetryStatus, Is.EqualTo("modified"));
        Assert.That(persistentOutcome.CreditTamperFiles, Does.Contain("website-themes.css"));

        var nonCreditTampered = IntegrityVerifier.Verify(
            manifest,
            sig,
            this._publicKeyPem,
            p => p == "server/HNMO.Startup.dll" ? Encoding.UTF8.GetBytes("tampered") : files.GetValueOrDefault(p));
        var nonCreditCalls = 0;
        var nonCreditOutcome = StartupIntegrityGate.VerifyRuntimeRefresh(
            () =>
            {
                nonCreditCalls++;
                return nonCreditTampered;
            },
            isPackagedBuild: true);
        Assert.That(nonCreditCalls, Is.EqualTo(1));
        Assert.That(nonCreditOutcome.CreditTamperConfirmed, Is.False);
        Assert.That(nonCreditOutcome.ShouldScheduleCleanShutdown, Is.False);
        Assert.That(nonCreditOutcome.TelemetryStatus, Is.EqualTo("modified"));
    }

    /// <summary>
    /// Missing or antivirus-quarantined <c>.ps1</c>/<c>.vbs</c> launcher scripts must never brick startup as a credit tamper,
    /// while <c>package-signing.py</c> excludes them from <c>credit</c> role and modified real credit files still refuse.
    /// </summary>
    [Test]
    public void StartupIntegrityGate_DoesNotRefuseOnMissingLauncherScripts_WhileModifiedCreditStillRefuses()
    {
        var files = new Dictionary<string, byte[]>
        {
            ["launcher/hnmo-tray.ps1"] = Encoding.UTF8.GetBytes("# tray"),
            ["launcher/start-hidden.vbs"] = Encoding.UTF8.GetBytes("' hidden"),
            ["web/wwwroot/website-themes.css"] = Encoding.UTF8.GetBytes("theme"),
        };

        var sb = new StringBuilder();
        sb.Append("{\n  \"projectId\": \"test\",\n");
        sb.Append($"  \"buildStamp\": \"{HnmoBuildStamp.Stamp}\",\n");
        sb.Append("  \"created\": \"2026-12-17T00:00:00Z\",\n  \"algorithm\": \"SHA-256\",\n  \"files\": [\n");
        sb.Append($"    {{ \"path\": \"launcher/hnmo-tray.ps1\", \"sha256\": \"{Convert.ToHexString(SHA256.HashData(files["launcher/hnmo-tray.ps1"])).ToLowerInvariant()}\", \"role\": \"credit\" }},\n");
        sb.Append($"    {{ \"path\": \"launcher/start-hidden.vbs\", \"sha256\": \"{Convert.ToHexString(SHA256.HashData(files["launcher/start-hidden.vbs"])).ToLowerInvariant()}\", \"role\": \"credit\" }},\n");
        sb.Append($"    {{ \"path\": \"web/wwwroot/website-themes.css\", \"sha256\": \"{Convert.ToHexString(SHA256.HashData(files["web/wwwroot/website-themes.css"])).ToLowerInvariant()}\", \"role\": \"credit\" }}\n");
        sb.Append("  ]\n}\n");
        var manifest = Encoding.UTF8.GetBytes(sb.ToString());
        var signer = new Ed25519Signer();
        signer.Init(true, (Ed25519PrivateKeyParameters)this._keyPair.Private);
        signer.BlockUpdate(manifest, 0, manifest.Length);
        var sig = signer.GenerateSignature();

        // Quarantined/missing launcher scripts must NOT brick the host even under packaged "refuse".
        var missingScriptsResult = IntegrityVerifier.Verify(
            manifest,
            sig,
            this._publicKeyPem,
            p => p is "launcher/hnmo-tray.ps1" or "launcher/start-hidden.vbs" ? null : files.GetValueOrDefault(p));
        Assert.That(missingScriptsResult.Status, Is.EqualTo(IntegrityStatus.FileMismatch));
        Assert.That(missingScriptsResult.HasCreditMismatch, Is.False);
        Assert.That(missingScriptsResult.ShouldRefuseStartup(allowOnMismatch: true, isPackagedBuild: true), Is.False);

        var missingScriptsDecision = StartupIntegrityGate.Evaluate(missingScriptsResult, "refuse", isPackagedBuild: true);
        Assert.That(missingScriptsDecision.Allowed, Is.True);

        // Negative control: modified real credit file STILL triggers credit tamper refusal with restore/reinstall wording.
        var tamperedCreditResult = IntegrityVerifier.Verify(
            manifest,
            sig,
            this._publicKeyPem,
            p => p == "web/wwwroot/website-themes.css" ? Encoding.UTF8.GetBytes("modified") : files.GetValueOrDefault(p));
        Assert.That(tamperedCreditResult.HasCreditMismatch, Is.True);
        var tamperedDecision = StartupIntegrityGate.Evaluate(tamperedCreditResult, "warn", isPackagedBuild: true);
        Assert.That(tamperedDecision.Allowed, Is.False);
        Assert.That(tamperedDecision.RefusalReason, Does.Contain("restore or reinstall").And.Contain("khôi phục hoặc cài đặt lại"));
    }

    private static object InvokeGateEvaluate(Type gateType, object result, string onMismatchConfig)
    {
        var method = gateType.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
            .Single(m => m.Name == "Evaluate");
        var parameters = method.GetParameters();
        var args = new object?[parameters.Length];
        args[0] = result;
        args[1] = onMismatchConfig;
        if (parameters.Length > 2)
        {
            args[2] = false;
        }

        if (parameters.Length > 3)
        {
            args[3] = true;
        }

        if (parameters.Length > 4)
        {
            args[4] = null;
        }

        return method.Invoke(null, args)!;
    }

    private static bool GetBoolProperty(object instance, string name)
        => (bool)instance.GetType().GetProperty(name)!.GetValue(instance)!;

    private static string? GetStringProperty(object instance, string name)
        => (string?)instance.GetType().GetProperty(name)!.GetValue(instance);

    private static (int ExitCode, string Output) RunDotnet(string workingDir, params string[] arguments)
    {
        var psi = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = workingDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var arg in arguments)
        {
            psi.ArgumentList.Add(arg);
        }

        using var proc = Process.Start(psi)!;
        var output = new StringBuilder();
        var sync = new System.Threading.Lock();
        proc.OutputDataReceived += (_, e) =>
        {
            if (e.Data is not null)
            {
                lock (sync)
                {
                    output.AppendLine(e.Data);
                }
            }
        };
        proc.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is not null)
            {
                lock (sync)
                {
                    output.AppendLine(e.Data);
                }
            }
        };
        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();

        if (!proc.WaitForExit(90_000))
        {
            try
            {
                proc.Kill(entireProcessTree: true);
            }
            catch (Exception)
            {
            }

            throw new TimeoutException($"dotnet {string.Join(' ', arguments)} timed out after 90s.");
        }

        proc.WaitForExit();
        lock (sync)
        {
            return (proc.ExitCode, output.ToString());
        }
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "VERSION"))
                && Directory.Exists(Path.Combine(dir.FullName, "server"))
                && Directory.Exists(Path.Combine(dir.FullName, "client")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Could not locate HNMO repository root.");
    }

    private void WriteSignedIntegrityManifest(string serverDir, string contentRoot, (string Path, bool IsCredit)[] files)
    {
        var sb = new StringBuilder();
        sb.Append("{\n");
        sb.Append("  \"projectId\": \"test\",\n");
        sb.Append($"  \"buildStamp\": \"{HnmoBuildStamp.Stamp}\",\n");
        sb.Append("  \"created\": \"2026-12-17T00:00:00Z\",\n");
        sb.Append("  \"algorithm\": \"SHA-256\",\n");
        sb.Append("  \"files\": [\n");
        for (var i = 0; i < files.Length; i++)
        {
            var (rel, isCredit) = files[i];
            var bytes = File.ReadAllBytes(Path.Combine(contentRoot, rel));
            var hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
            var role = isCredit ? ", \"role\": \"credit\"" : string.Empty;
            var comma = i < files.Length - 1 ? "," : string.Empty;
            sb.Append($"    {{ \"path\": \"{rel}\", \"sha256\": \"{hash}\"{role} }}{comma}\n");
        }

        sb.Append("  ]\n}\n");
        var manifestBytes = Encoding.UTF8.GetBytes(sb.ToString());
        File.WriteAllBytes(Path.Combine(serverDir, IntegrityVerifier.ManifestFileName), manifestBytes);

        var signer = new Ed25519Signer();
        signer.Init(true, (Ed25519PrivateKeyParameters)this._keyPair.Private);
        signer.BlockUpdate(manifestBytes, 0, manifestBytes.Length);
        var sig = signer.GenerateSignature();
        File.WriteAllText(Path.Combine(serverDir, IntegrityVerifier.SignatureFileName), Convert.ToBase64String(sig));
    }

    /// <summary>Isolated load context resolving packaged assemblies from a temporary build directory.</summary>
    private sealed class IsolatedPackagedLoadContext(string dependencyDir) : AssemblyLoadContext(isCollectible: true)
    {
        /// <summary>Loads an assembly from memory bytes to avoid locking DLL files on Windows.</summary>
        /// <param name="assemblyPath">Path to the assembly binary.</param>
        /// <returns>The loaded assembly.</returns>
        public Assembly LoadFromFileBytes(string assemblyPath)
        {
            using var stream = File.OpenRead(assemblyPath);
            return this.LoadFromStream(stream);
        }

        /// <inheritdoc/>
        protected override Assembly? Load(AssemblyName assemblyName)
        {
            var localCandidate = Path.Combine(dependencyDir, assemblyName.Name + ".dll");
            if (File.Exists(localCandidate))
            {
                return this.LoadFromFileBytes(localCandidate);
            }

            var hostCandidate = Path.Combine(AppContext.BaseDirectory, assemblyName.Name + ".dll");
            return File.Exists(hostCandidate) ? this.LoadFromFileBytes(hostCandidate) : null;
        }
    }
}
