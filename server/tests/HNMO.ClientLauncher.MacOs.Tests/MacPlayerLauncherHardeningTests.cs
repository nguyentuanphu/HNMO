// <copyright file="MacPlayerLauncherHardeningTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.MacOs.Tests;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using HNMO.ClientLauncher.Core;

[TestFixture]
public sealed class MacPlayerLauncherHardeningTests
{
    private const string InitialHexKey = "00112233445566778899AABBCCDDEEFF00112233445566778899AABBCCDDEEFF";
    private string _tempDir = string.Empty;

    [SetUp]
    public void SetUp()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), "hnmo-mac-harden-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._tempDir);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(this._tempDir))
        {
            try
            {
                Directory.Delete(this._tempDir, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    [TestCase(CredentialStoreStatus.Locked)]
    [TestCase(CredentialStoreStatus.Denied)]
    [TestCase(CredentialStoreStatus.TimedOut)]
    [TestCase(CredentialStoreStatus.Unavailable)]
    [TestCase(CredentialStoreStatus.Error)]
    public async Task MacOsCredentialStore_NonMissingReadStatus_NeverCreatesOrOverwritesKeyAndKeepsVaultAsync(
        CredentialStoreStatus failingStatus)
    {
        var vaultDir = Path.Combine(this._tempDir, "vault-" + failingStatus);
        var workingRunner = new StubKeychainRunner(
            readResult: new KeychainReadResult(CredentialStoreStatus.Found, InitialHexKey, 0),
            writeResult: new KeychainWriteResult(CredentialStoreStatus.Saved, 0));
        var workingStore = new MacOsCredentialStore(vaultDir, workingRunner);

        var initialSave = await workingStore.SaveAsync("srv-main", "player1", "Pass With Spaces 123!");
        Assert.That(initialSave.Saved, Is.True);
        var vaultFiles = Directory.GetFiles(vaultDir, "*.vault");
        Assert.That(vaultFiles.Length, Is.EqualTo(1));
        var originalBlob = await File.ReadAllBytesAsync(vaultFiles[0]);

        var failingRunner = new StubKeychainRunner(
            readResult: new KeychainReadResult(failingStatus, null, null, "Simulated " + failingStatus),
            writeResult: new KeychainWriteResult(CredentialStoreStatus.Saved, 0));
        var failingStore = new MacOsCredentialStore(vaultDir, failingRunner);

        var retrySave = await failingStore.SaveAsync("srv-main", "player1", "NewPassword!");
        var retryLoad = await failingStore.TryLoadAsync("srv-main");
        Assert.Multiple(() =>
        {
            Assert.That(retrySave.Saved, Is.False);
            Assert.That(retrySave.Status, Is.EqualTo(failingStatus));
            Assert.That(failingRunner.WriteCalls, Is.Zero, "Writer must never run when Keychain read did not return NotFound.");
            Assert.That(retryLoad.Status, Is.EqualTo(failingStatus));
            Assert.That(retryLoad.Credentials, Is.Null);
            Assert.That(File.ReadAllBytes(vaultFiles[0]), Is.EqualTo(originalBlob));
        });

        var recoveredLoad = await workingStore.TryLoadAsync("srv-main");
        Assert.Multiple(() =>
        {
            Assert.That(recoveredLoad.Status, Is.EqualTo(CredentialStoreStatus.Found));
            Assert.That(recoveredLoad.Credentials, Is.EqualTo(("player1", "Pass With Spaces 123!")));
        });
    }

    [Test]
    public async Task MacOsCredentialStore_NotFound_CreatesKeyOnceAndRoundTripsUtf8VaultWithOwnerOnlyModeAsync()
    {
        var vaultDir = Path.Combine(this._tempDir, "vault-new");
        var runner = new StubKeychainRunner(
            readResult: new KeychainReadResult(CredentialStoreStatus.NotFound, null, 44),
            writeResult: new KeychainWriteResult(CredentialStoreStatus.Saved, 0),
            persistOnWrite: true);
        var store = new MacOsCredentialStore(vaultDir, runner);

        var saved = await store.SaveAsync("srv-vi", "hiệp sĩ", "Mật khẩu \"đặc biệt\" \\ 123!");
        Assert.Multiple(() =>
        {
            Assert.That(saved.Saved, Is.True);
            Assert.That(saved.Status, Is.EqualTo(CredentialStoreStatus.Saved));
            Assert.That(runner.WriteCalls, Is.EqualTo(1));
        });

        var loaded = await store.TryLoadAsync("srv-vi");
        Assert.Multiple(() =>
        {
            Assert.That(loaded.Status, Is.EqualTo(CredentialStoreStatus.Found));
            Assert.That(loaded.Credentials, Is.EqualTo(("hiệp sĩ", "Mật khẩu \"đặc biệt\" \\ 123!")));
        });

        if (!OperatingSystem.IsWindows())
        {
            var vaultFile = Directory.GetFiles(vaultDir, "*.vault")[0];
            Assert.That(File.GetUnixFileMode(vaultDir), Is.EqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute));
            Assert.That(File.GetUnixFileMode(vaultFile), Is.EqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite));
        }
    }

    [Test]
    public void MacOsCredentialStore_EscapeAndBuildCommand_HandleSpecialCharsAndOmitOverwriteFlag()
    {
        var escaped = MacOsCredentialStore.EscapeInteractiveArgument("a\"b\\c $` d");
        Assert.That(escaped, Is.EqualTo("\"a\\\"b\\\\c $` d\""));

        Assert.Throws<ArgumentException>(() => MacOsCredentialStore.EscapeInteractiveArgument("line1\nline2"));
        Assert.Throws<ArgumentException>(() => MacOsCredentialStore.EscapeInteractiveArgument("line1\rline2"));
        Assert.Throws<ArgumentException>(() => MacOsCredentialStore.EscapeInteractiveArgument("null\0byte"));

        var cmd = MacOsCredentialStore.BuildAddGenericPasswordCommand("org.hnmo.launcher.account", "hnmo-credential-vault-v1", "p\"w\\1");
        Assert.Multiple(() =>
        {
            Assert.That(cmd, Does.StartWith("add-generic-password "));
            Assert.That(cmd, Does.Not.Contain(" -U "));
            Assert.That(cmd, Does.Contain("-w \"p\\\"w\\\\1\""));
        });

        Assert.Throws<ArgumentException>(() => MacOsCredentialStore.BuildAddGenericPasswordCommand("bad service", "acct", "abc"));
        Assert.Throws<ArgumentException>(() => MacOsCredentialStore.BuildAddGenericPasswordCommand("org.hnmo", "bad\"acct", "abc"));
    }

    [Test]
    public void MacOsCredentialStore_ClassifyReadAndWriteResults_HandlesExitCodesAndStderr()
    {
        Assert.Multiple(() =>
        {
            Assert.That(MacOsCredentialStore.ClassifyReadResult(new HelperProcessResult(false, 0, "ABCDEF", string.Empty)).Status, Is.EqualTo(CredentialStoreStatus.Found));
            Assert.That(MacOsCredentialStore.ClassifyReadResult(new HelperProcessResult(false, 44, string.Empty, "not found")).Status, Is.EqualTo(CredentialStoreStatus.NotFound));
            Assert.That(MacOsCredentialStore.ClassifyReadResult(new HelperProcessResult(false, 36, string.Empty, "User interaction is not allowed")).Status, Is.EqualTo(CredentialStoreStatus.Locked));
            Assert.That(MacOsCredentialStore.ClassifyReadResult(new HelperProcessResult(false, 128, string.Empty, "User canceled")).Status, Is.EqualTo(CredentialStoreStatus.Denied));
            Assert.That(MacOsCredentialStore.ClassifyReadResult(new HelperProcessResult(true, null, string.Empty, string.Empty)).Status, Is.EqualTo(CredentialStoreStatus.TimedOut));

            Assert.That(MacOsCredentialStore.ClassifyWriteResult(new HelperProcessResult(false, 0, string.Empty, string.Empty)).Status, Is.EqualTo(CredentialStoreStatus.Saved));
            Assert.That(MacOsCredentialStore.ClassifyWriteResult(new HelperProcessResult(false, 0, string.Empty, "SecKeychainItemCreateFromContent: The specified item already exists")).Status, Is.EqualTo(CredentialStoreStatus.Error));
            Assert.That(MacOsCredentialStore.ClassifyWriteResult(new HelperProcessResult(false, 0, string.Empty, "errSecInteractionNotAllowed")).Status, Is.EqualTo(CredentialStoreStatus.Locked));
            Assert.That(MacOsCredentialStore.ClassifyWriteResult(new HelperProcessResult(false, 0, string.Empty, "errSecUserCanceled")).Status, Is.EqualTo(CredentialStoreStatus.Denied));
            Assert.That(MacOsCredentialStore.ClassifyWriteResult(new HelperProcessResult(true, null, string.Empty, string.Empty)).Status, Is.EqualTo(CredentialStoreStatus.TimedOut));
        });
    }

    [Test]
    public async Task MacOsCredentialStore_ProcessRunner_DrainsLargeStderrAndKillsTimedOutHelperAsync()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var scriptPath = Path.Combine(this._tempDir, "slow-security.sh");
        await File.WriteAllTextAsync(
            scriptPath,
            "#!/bin/sh\nawk 'BEGIN{for(i=0;i<2000;i++) print \"stderr-padding-01234567890123456789012345678901234567890123456789\"}' >&2\nsleep 30\n");
        File.SetUnixFileMode(scriptPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        var runner = MacOsCredentialStore.CreateProcessKeychainRunner(TimeSpan.FromMilliseconds(500), scriptPath);
        var sw = Stopwatch.StartNew();
        var result = await runner.ReadSecretAsync("org.hnmo.launcher.account", "hnmo-credential-vault-v1");
        sw.Stop();

        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo(CredentialStoreStatus.TimedOut));
            Assert.That(sw.Elapsed, Is.LessThan(TimeSpan.FromSeconds(5)));
        });
    }

    [Test]
    public async Task MacOsCredentialStore_ProcessRunner_HandlesFoundAndNotFoundAsync()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var foundScript = Path.Combine(this._tempDir, "found-security.sh");
        await File.WriteAllTextAsync(foundScript, $"#!/bin/sh\necho '{InitialHexKey}'\nexit 0\n");
        File.SetUnixFileMode(foundScript, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        var missingScript = Path.Combine(this._tempDir, "missing-security.sh");
        await File.WriteAllTextAsync(missingScript, "#!/bin/sh\necho 'SecKeychainSearchCopyNext: The specified item could not be found in the keychain.' >&2\nexit 44\n");
        File.SetUnixFileMode(missingScript, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        var foundResult = await MacOsCredentialStore.CreateProcessKeychainRunner(TimeSpan.FromSeconds(3), foundScript)
            .ReadSecretAsync("org.hnmo.launcher.account", "hnmo-credential-vault-v1");
        var missingResult = await MacOsCredentialStore.CreateProcessKeychainRunner(TimeSpan.FromSeconds(3), missingScript)
            .ReadSecretAsync("org.hnmo.launcher.account", "hnmo-credential-vault-v1");

        Assert.Multiple(() =>
        {
            Assert.That(foundResult.Status, Is.EqualTo(CredentialStoreStatus.Found));
            Assert.That(foundResult.Secret, Is.EqualTo(InitialHexKey));
            Assert.That(missingResult.Status, Is.EqualTo(CredentialStoreStatus.NotFound));
        });
    }

    [Test]
    public void LauncherFailureMessages_ReturnsDistinctBilingualMessagesAndRedactsLog()
    {
        var logPath = Path.Combine(this._tempDir, "err.log");

        var roEx = new IOException("Read-only file system") { HResult = 30 };
        var quotaEx = new IOException("Disk quota exceeded") { HResult = 69 };
        var dnsEx = new HttpRequestException(HttpRequestError.NameResolutionError, "No such host");
        var refusedEx = new SocketException((int)SocketError.ConnectionRefused);
        var timeoutEx = new TaskCanceledException("Request timed out");
        var tlsEx = new AuthenticationException("Certificate expired");
        var httpUrlEx = new UntrustedUpdateUrlException("http://example.com/manifest.json?ticket=TOP_SECRET_TICKET");

        Assert.Multiple(() =>
        {
            Assert.That(LauncherFailureMessages.FormatException(roEx, LauncherLanguage.English, logPath), Does.Contain("read-only volume"));
            Assert.That(LauncherFailureMessages.FormatException(roEx, LauncherLanguage.Vietnamese, logPath), Does.Contain("chỉ đọc"));

            Assert.That(LauncherFailureMessages.FormatException(quotaEx, LauncherLanguage.English, logPath), Does.Contain("disk space"));
            Assert.That(LauncherFailureMessages.FormatException(quotaEx, LauncherLanguage.Vietnamese, logPath), Does.Contain("dung lượng trống"));

            Assert.That(LauncherFailureMessages.FormatException(dnsEx, LauncherLanguage.English, logPath), Does.Contain("game host address"));
            Assert.That(LauncherFailureMessages.FormatException(dnsEx, LauncherLanguage.Vietnamese, logPath), Does.Contain("server game"));

            Assert.That(LauncherFailureMessages.FormatException(refusedEx, LauncherLanguage.English, logPath), Does.Contain("isn't accepting connections"));
            Assert.That(LauncherFailureMessages.FormatException(refusedEx, LauncherLanguage.Vietnamese, logPath), Does.Contain("chủ server"));

            Assert.That(LauncherFailureMessages.FormatException(timeoutEx, LauncherLanguage.English, logPath), Does.Contain("timed out"));
            Assert.That(LauncherFailureMessages.FormatException(timeoutEx, LauncherLanguage.Vietnamese, logPath), Does.Contain("Hết thời gian chờ"));

            Assert.That(LauncherFailureMessages.FormatException(tlsEx, LauncherLanguage.English, logPath), Does.Contain("secure connection"));
            Assert.That(LauncherFailureMessages.FormatException(tlsEx, LauncherLanguage.Vietnamese, logPath), Does.Contain("chủ server"));

            Assert.That(httpUrlEx, Is.InstanceOf<InvalidOperationException>());
            Assert.That(LauncherFailureMessages.FormatException(httpUrlEx, LauncherLanguage.English, logPath), Does.Contain("https://"));
            Assert.That(LauncherFailureMessages.FormatException(httpUrlEx, LauncherLanguage.Vietnamese, logPath), Does.Contain("https://").And.Contain("chủ server"));
        });

        var logged = File.ReadAllText(logPath);
        Assert.That(logged, Does.Not.Contain("TOP_SECRET_TICKET"));
    }

    [Test]
    public void InputAndUriValidation_EnforcesStrictHostsIpv6AndMalformedPercentHandling()
    {
        Assert.Multiple(() =>
        {
            Assert.That(GameLauncher.ValidateClientHost("play.hnmo.example"), Is.EqualTo("play.hnmo.example"));
            Assert.That(GameLauncher.ValidateClientHost("127.0.0.1"), Is.EqualTo("127.0.0.1"));
            Assert.That(GameLauncher.ValidateClientHost("::1"), Is.EqualTo("::1"));
            Assert.That(GameLauncher.ValidateClientHost("-ufoo"), Is.Null);
            Assert.That(GameLauncher.ValidateClientHost("foo.-bar.example"), Is.Null);
            Assert.That(GameLauncher.ValidateClientHost("bad?host"), Is.Null);
            Assert.That(GameLauncher.ValidateClientHost("bad#host"), Is.Null);
            Assert.That(GameLauncher.ValidateClientHost("user@host"), Is.Null);
            Assert.That(GameLauncher.ValidateClientHost("a..b.example"), Is.Null);
            Assert.That(GameLauncher.ValidateClientHost("999.999.999.999"), Is.Null);
            Assert.That(GameLauncher.ValidateClientHost("[::1]"), Is.Null);
        });

        Assert.Multiple(() =>
        {
            Assert.That(ServerInputWindow.TryParseServerInput("[::1]:44406", out var v6, out _), Is.True);
            Assert.That(v6!.Host, Is.EqualTo("::1"));
            Assert.That(v6.Port, Is.EqualTo(44406));

            Assert.That(ServerInputWindow.TryParseServerInput("::1", out var bareV6, out _), Is.True);
            Assert.That(bareV6!.Host, Is.EqualTo("::1"));

            Assert.That(ServerInputWindow.TryParseServerInput("http://play.hnmo.example", out _, out var httpErr), Is.False);
            Assert.That(httpErr, Is.EqualTo("AddServerHttpNotAllowed"));

            Assert.That(ServerInputWindow.TryParseServerInput("http://127.0.0.1:8080", out var loopback, out _), Is.True);
            Assert.That(loopback!.Host, Is.EqualTo("127.0.0.1"));

            Assert.That(ServerInputWindow.TryParseServerInput("hnmo://join?host=127.0.0.1&name=100%", out _, out var uriErr), Is.False);
            Assert.That(uriErr, Is.EqualTo("ErrorJoinUriInvalid"));
        });

        Assert.DoesNotThrow(() =>
        {
            var ok = UriSchemeRegistrar.TryParseJoinUri("hnmo://join?host=127.0.0.1&name=100%", out var req);
            Assert.That(ok, Is.False);
            Assert.That(req, Is.Null);
        });
    }

    [Test]
    public void UpsertServer_SameServerIdDifferentHost_DoesNotHijackExistingEntry()
    {
        var servers = new List<SavedServerEntry>();
        var official = ServerCatalog.UpsertServer(
            servers,
            host: "play.hnmo.example",
            port: 44406,
            name: "Official",
            season: "s6",
            websiteUrl: "https://hnmo.example",
            serverId: "srv-1");

        var spoofed = ServerCatalog.UpsertServer(
            servers,
            host: "evil.example",
            port: 44406,
            name: "Hijacked",
            season: "s6",
            websiteUrl: "https://evil.example",
            serverId: "srv-1");

        Assert.Multiple(() =>
        {
            Assert.That(servers.Count, Is.EqualTo(2));
            Assert.That(spoofed, Is.Not.SameAs(official));
            Assert.That(official.Name, Is.EqualTo("Official"));
            Assert.That(official.Host, Is.EqualTo("play.hnmo.example"));
            Assert.That(official.WebsiteUrl, Is.EqualTo("https://hnmo.example"));
        });
    }

    /// <summary>A link with the website of a saved server but another host never gets the login of that server.</summary>
    /// <param name="serverId">The id in the link.</param>
    [TestCase("srv-1")]
    [TestCase(null)]
    public void AKnownWebsiteWithAnotherHostHasItsOwnLogin(string? serverId)
    {
        var servers = new List<SavedServerEntry>();
        var saved = ServerCatalog.UpsertServer(servers, "play.home.example", 44406, "Home", "s6", "https://home.example", "srv-1");

        var other = ServerCatalog.UpsertServer(servers, "other.example", 44406, "Home", "s6", "https://home.example", serverId);

        Assert.That(other, Is.Not.SameAs(saved));
        Assert.That(other.GetCredentialKey(), Is.Not.EqualTo(saved.GetCredentialKey()));
    }

    /// <summary>The login stays the same one when the realm changes and when the website tells its id.</summary>
    [Test]
    public void TheLoginOfAServerStaysItsOwn()
    {
        var server = new SavedServerEntry { Host = "Play.Home.example", Port = 44406, WebsiteUrl = "https://home.example/" };
        var key = server.GetCredentialKey();
        server.Port = 44506;
        server.ServerId = "srv-1";
        Assert.That(server.GetCredentialKey(), Is.EqualTo(key));
    }

    /// <summary>A login of 1.0.9 is found again when it can belong to one server alone.</summary>
    [Test]
    public void OldLoginsAreOnlyMovedWhenTheyAreClear()
    {
        var alone = new SavedServerEntry { ServerId = "a", Host = "a.example", Port = 44406, WebsiteUrl = "https://a.example" };
        var one = new SavedServerEntry { ServerId = "same", Host = "b.example", Port = 44406, WebsiteUrl = "https://b.example" };
        var two = new SavedServerEntry { ServerId = "SAME", Host = "c.example", Port = 44406, WebsiteUrl = "https://c.example" };

        var moved = ServerCatalog.FindMovedLogins([alone, one, two], s => s.GetLegacyCredentialKey(), s => s.GetCredentialKey());

        Assert.That(moved.Select(pair => (pair.Key, pair.Value)), Is.EqualTo(new[] { (alone, ("a", alone.GetCredentialKey())) }));
    }

    [Test]
    public void SingleInstanceJoinIpc_PrivateDirectoryAndSocketUseOwnerOnlyPermissions()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var defaultEndpoint = SingleInstanceJoinIpc.GetDefaultEndpoint();
        Assert.That(Encoding.UTF8.GetByteCount(defaultEndpoint), Is.LessThanOrEqualTo(103));

        // Keep path short for macOS 104-byte Unix domain socket sun_path limit.
        var privateDir = Path.Combine("/tmp", "hm-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            Assert.That(SingleInstanceJoinIpc.EnsurePrivateDirectory(privateDir), Is.True);
            var socketPath = Path.Combine(privateDir, "join.sock");

            using var primary = SingleInstanceJoinIpc.TryAcquirePrimary(socketPath);
            Assert.That(primary, Is.Not.Null);
            Assert.Multiple(() =>
            {
                if (!OperatingSystem.IsWindows())
                {
                    Assert.That(File.GetUnixFileMode(privateDir), Is.EqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute));
                    Assert.That(File.GetUnixFileMode(socketPath), Is.EqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite));
                }

                Assert.That(SingleInstanceJoinIpc.TryAcquirePrimary(socketPath), Is.Null);
            });
        }
        finally
        {
            if (Directory.Exists(privateDir))
            {
                try
                {
                    Directory.Delete(privateDir, recursive: true);
                }
                catch (IOException)
                {
                }
            }
        }
    }

    [Test]
    public async Task UpdatePaths_RedirectOutOfAppBundleAndSurfaceResignFailureAsync()
    {
        var userData = Path.Combine(this._tempDir, "user-data");
        var bundledRoot = Path.Combine(this._tempDir, "Applications", "HNMO.app", "Contents", "Resources");

        var targetRoot = ClientHostUpdater.ResolveUpdateTargetRoot(bundledRoot, userData, forceBundleRedirect: true);
        var stagingRoot = ClientUpdateTransactionStore.ResolveStagingRoot(bundledRoot, userData, forceBundleRedirect: true);
        var cacheRoot = ClientUpdateTransactionStore.ResolveDownloadCacheDirectory(bundledRoot, userData, forceBundleRedirect: true);

        Assert.Multiple(() =>
        {
            Assert.That(targetRoot, Does.StartWith(Path.GetFullPath(userData)));
            Assert.That(targetRoot, Does.Not.Contain("HNMO.app"));
            Assert.That(stagingRoot, Does.StartWith(Path.GetFullPath(userData)));
            Assert.That(cacheRoot, Does.StartWith(Path.GetFullPath(userData)));
        });

        if (!OperatingSystem.IsWindows())
        {
            var okShim = Path.Combine(this._tempDir, "ok-xattr.sh");
            var failShim = Path.Combine(this._tempDir, "fail-codesign.sh");
            await File.WriteAllTextAsync(okShim, "#!/bin/sh\nexit 0\n");
            await File.WriteAllTextAsync(failShim, "#!/bin/sh\necho 'seal failed' >&2\nexit 1\n");
            File.SetUnixFileMode(okShim, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            File.SetUnixFileMode(failShim, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

            var (ok, error) = await ClientHostUpdater.RefreshMacOsAdHocSignatureAsync(bundledRoot, xattrPath: okShim, codesignPath: failShim);
            Assert.Multiple(() =>
            {
                Assert.That(ok, Is.False);
                Assert.That(error, Does.Contain("codesign failed").And.Contain("seal failed"));
            });
        }
    }

    [Test]
    public void Localization_CoversNewKeysInEnAndViWithStandardWording()
    {
        var keys = LauncherLocalization.GetAllKeys();
        Assert.Multiple(() =>
        {
            Assert.That(LauncherLocalization.Get("HeaderSubtitle", LauncherLanguage.Vietnamese), Is.Not.EqualTo(LauncherLocalization.Get("HeaderSubtitle", LauncherLanguage.English)));
            Assert.That(LauncherLocalization.Get("HeroEyebrow", LauncherLanguage.Vietnamese), Does.Not.Contain("HOÀI NIỆM"));
            foreach (var key in keys)
            {
                var en = LauncherLocalization.Get(key, LauncherLanguage.English);
                var vi = LauncherLocalization.Get(key, LauncherLanguage.Vietnamese);
                Assert.That(en, Is.Not.Empty, $"Missing EN text for {key}");
                Assert.That(vi, Is.Not.Empty, $"Missing VI text for {key}");
                Assert.That(vi, Does.Not.Contain("chủ máy chủ"), $"Found old wording in {key}");
            }

            foreach (CredentialStoreStatus status in Enum.GetValues<CredentialStoreStatus>())
            {
                if (status is CredentialStoreStatus.Found or CredentialStoreStatus.NotFound)
                {
                    continue;
                }

                Assert.That(LauncherFailureMessages.KeychainStatus(status, LauncherLanguage.English), Is.Not.Empty);
                Assert.That(LauncherFailureMessages.KeychainStatus(status, LauncherLanguage.Vietnamese), Is.Not.Empty);
            }
        });
    }

    private sealed class StubKeychainRunner : IMacOsKeychainRunner
    {
        private readonly bool _persistOnWrite;
        private readonly KeychainWriteResult _writeResult;
        private KeychainReadResult _readResult;

        public StubKeychainRunner(
            KeychainReadResult readResult,
            KeychainWriteResult writeResult,
            bool persistOnWrite = false)
        {
            this._readResult = readResult;
            this._writeResult = writeResult;
            this._persistOnWrite = persistOnWrite;
        }

        public int WriteCalls { get; private set; }

        public Task<KeychainReadResult> ReadSecretAsync(string service, string account, CancellationToken cancellationToken = default) =>
            Task.FromResult(this._readResult);

        public Task<KeychainWriteResult> WriteSecretAsync(string service, string account, string secret, CancellationToken cancellationToken = default)
        {
            this.WriteCalls++;
            if (this._persistOnWrite && this._writeResult.Status == CredentialStoreStatus.Saved)
            {
                this._readResult = new KeychainReadResult(CredentialStoreStatus.Found, secret, 0);
            }

            return Task.FromResult(this._writeResult);
        }
    }
}
