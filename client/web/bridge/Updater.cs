// HNMO updates (owner's choices, 2026-11-21): the host presses "Update" in the admin panel; only the files that changed
// are downloaded (manifest.json lists every file of a version with its SHA-256; the files are stored by hash on the
// update storage); the save game is never touched, the database is backed up first, and when the new version doesn't
// start, the old files and the database come back. The HNMO developer's hub says which version is offered
// (/api/latest) and where its files are.
//
// The steps: this program (the launcher) downloads and checks the changed files into save/updates/<version>, backs up
// the save game, copies itself to save/updates/runner and starts that copy with --apply-update, then stops HNMO.
// The copy waits for HNMO to end, swaps the files (the old ones go to save/updates/<version>/backup), starts HNMO
// again the way the host does (the tray icon on Windows, start-hnmo.sh elsewhere) and waits for the game and the admin
// panel. If they don't come, it puts the old files back, starts the old version and restores the backup.
//
// Release signing (i172, UpdateTrust.cs): an offer that carries the signed manifest (the exact manifest.json bytes and
// manifest.json.sig, Ed25519, keys built into this program) is checked before the host can press Update: signature,
// schema, version (newer only), target, paths, sizes and hashes, and the hub's file list and buildMetadata must equal the
// signed ones. A folder installed from a signed release (it has manifest.json.sig, or its manifest says channel
// "official") accepts only signed offers; an unsigned (legacy or development) folder still takes unsigned offers, and a
// signed offer to it is verified the same way (the migration path). The signed bytes are installed unchanged. Files
// are checked against the disk, not only the old manifest; staged files are checked again before anything is replaced,
// and an installer that stops half-way is undone at the next start (save/updates/<version>/journal.jsonl).
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using HNMO.Interfaces;

/// <summary>One file of a version (manifest.json).</summary>
internal sealed record UpdateFile(
    [property: JsonPropertyName("path")] string Path,
    [property: JsonPropertyName("size")] long Size,
    [property: JsonPropertyName("sha256")] string Sha256,
    [property: JsonPropertyName("exec")] bool Exec = false);

/// <summary>A version's manifest: every file of the HNMO folder but the save game.</summary>
internal sealed record UpdateManifest(
    [property: JsonPropertyName("version")] string Version,
    [property: JsonPropertyName("build")] string? Build,
    [property: JsonPropertyName("files")] List<UpdateFile> Files);

/// <summary>What the copy started with --apply-update does: put these files in place, take those away.</summary>
internal sealed record UpdatePlan(
    string Root,
    string FromVersion,
    string ToVersion,
    string StagingFolder,
    string BackupFolder,
    List<UpdateFile> Copies,
    List<string> Removes,
    string? BackupZip,
    int WebPort,
    int AdminPort,
    string? NewManifest = null,
    string? NewManifestSignature = null,
    int[]? ExtraPorts = null,
    int[]? ExtraAdminPorts = null,
    string? SaveDir = null);

/// <summary>The state the admin panel shows.</summary>
/// <remarks>
/// The builds (which source built them, from version.json's buildMetadata): the one installed in the folder now, the one
/// this launcher started with, and the offered one when the hub names its build. Shown only; the version rules decide.
/// </remarks>
internal sealed record UpdateStatus(
    string Current,
    string? Latest,
    string? Notes,
    bool Available,
    string State,
    int Percent,
    string? Message,
    long DownloadBytes,
    int ChangedFiles,
    PackageBuildInfo? Installed = null,
    PackageBuildInfo? Running = null,
    PackageBuildInfo? AvailableBuild = null,
    string? OfferProblem = null,
    bool OfferSigned = false,
    bool Planned = false,
    long DownloadedBytes = 0,
    bool CheckFailed = false,
    string? MessageKey = null,
    bool TestVersion = false);

/// <summary>Checks for, downloads and starts the installation of HNMO updates (the launcher's side).</summary>
internal sealed class HnmoUpdater
{
    /// <summary>What the host reads when a downloaded file isn't the one of the signed update.</summary>
    private const string WrongFileMessage = "A downloaded file doesn't match its hash; nothing was changed. Try again later.";

    /// <summary>Message key when an update finished and no Season 6.3 world-data move is pending.</summary>
    internal const string UpdatedMessageKey = "updated";

    /// <summary>Message key when an update finished while Season 6.3 world data is still being moved.</summary>
    internal const string UpdatedMovingWorldDataMessageKey = "updatedMovingWorldData";

    /// <summary>Message key when an update finished but the accompanying Season 6.3 world-data move failed.</summary>
    internal const string UpdatedMoveFailedMessageKey = "updatedMoveFailed";

    /// <summary>The name of the HTTP client for update downloads: it follows no redirect (a token never goes elsewhere).</summary>
    public const string DownloadClientName = "hnmo-updates";

    /// <summary>The detached signature of manifest.json (tools/package-signing.py).</summary>
    public const string SignatureFileName = "manifest.json.sig";

    /// <summary>
    /// Gets the per-OS package target of this computer (I7): the one the update check names, and the only one a portable
    /// folder may move to.
    /// </summary>
    /// <returns>win-x64 (also on Windows on ARM64, which runs it through x64 emulation), macos (one package for Apple silicon and Intel), linux-arm64 or linux-x64.</returns>
    public static string CurrentHostTarget()
    {
        if (OperatingSystem.IsWindows())
        {
            return "win-x64";
        }

        if (OperatingSystem.IsMacOS())
        {
            return "macos";
        }

        return System.Runtime.InteropServices.RuntimeInformation.OSArchitecture == System.Runtime.InteropServices.Architecture.Arm64
            ? "linux-arm64"
            : "linux-x64";
    }

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private readonly string _root;
    private readonly UpdateTrust _trust;
    private readonly string _saveDir;
    private readonly int _webPort;
    private readonly int _adminPort;
    private readonly IHttpClientFactory _clients;
    private readonly ILogger _logger;
    private readonly object _gate = new();
    private readonly Func<int>? _resolveAdminPort;
    private readonly Func<string>? _machineIdProvider;
    private readonly Func<string>? _legacyMachineIdProvider;
    private readonly Func<bool>? _isRestoreBlocked;
    private string? _latest;
    private string? _notes;
    private string? _filesUrl;
    private string? _updateToken;
    private List<UpdateFile>? _authorizedFiles;
    private PackageBuildInfo? _availableBuild;
    private ParsedManifest? _signedOffer;
    private byte[]? _signedOfferSignature;
    private string? _offerProblem;
    private string _state = "idle";
    private (DateTime WrittenUtc, long Length) _lastResultSeen;
    private int _percent;
    private string? _message;
    private string? _messageKey;
    private long _downloadBytes;
    private int _changedFiles;
    private bool _planned;
    private long _downloadedBytes;
    private bool _testVersion;

    /// <summary>Initializes a new instance of the <see cref="HnmoUpdater"/> class.</summary>
    /// <param name="root">The HNMO folder (the one with version.json and manifest.json).</param>
    /// <param name="saveDir">The save folder.</param>
    /// <param name="webPort">The game's web port.</param>
    /// <param name="adminPort">The admin panel's port.</param>
    /// <param name="clients">The HTTP clients.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="machineIdProvider">Optional override for tests.</param>
    /// <param name="legacyMachineIdProvider">Optional override for tests.</param>
    /// <param name="trust">The signing keys (tests); the ones built into this program by default.</param>
    /// <param name="resolveAdminPort">Optional resolver for the live primary AdminPanel port.</param>
    /// <param name="isRestoreBlocked">Optional callback checking whether a backup restore is active.</param>
    public HnmoUpdater(
        string root,
        string saveDir,
        int webPort,
        int adminPort,
        IHttpClientFactory clients,
        ILogger logger,
        Func<string>? machineIdProvider = null,
        Func<string>? legacyMachineIdProvider = null,
        UpdateTrust? trust = null,
        Func<bool>? isRestoreBlocked = null,
        Func<int>? resolveAdminPort = null)
    {
        this._root = root;
        this._trust = trust ?? UpdateTrust.Embedded;
        this._saveDir = saveDir;
        this._webPort = webPort;
        this._adminPort = adminPort;
        this._resolveAdminPort = resolveAdminPort;
        this._clients = clients;
        this._logger = logger;
        this._machineIdProvider = machineIdProvider;
        this._legacyMachineIdProvider = legacyMachineIdProvider;
        this._isRestoreBlocked = isRestoreBlocked;
        this.ReadLastResult();
    }

    /// <summary>Gets or sets what runs instead of the installer (tests: nothing is installed, HNMO is only asked to stop).</summary>
    internal static Action? StartInstallerForTests { get; set; }

    private int CurrentAdminPort => this._resolveAdminPort?.Invoke() is int p and > 0 ? p : this._adminPort;

    /// <summary>
    /// Gets how the last update check ended (the host update flow, HostUpdateService.cs, tells a refusal from an offline
    /// hub): "offered", "refused" (the hub answered 403 or 404, also to the question without a licence),
    /// "invalid" (the offer was refused here), "unreachable", or <c>null</c> before the first check; and the detail.
    /// </summary>
    public (string? Kind, string? Detail) LastCheck { get; private set; }

    /// <summary>Gets a value indicating whether an update is downloading or installing right now.</summary>
    public bool IsBusy
    {
        get
        {
            lock (this._gate)
            {
                return this._state is "downloading" or "installing";
            }
        }
    }

    /// <summary>Gets or sets a callback invoked after a newly verified Hub feature policy is persisted to disk.</summary>
    internal Action? OnFeaturePolicyUpdated { get; set; }

    /// <summary>Gets a value indicating whether the hub's offer of a newer version is held (checked, ready to download).</summary>
    public bool HasOffer
    {
        get
        {
            lock (this._gate)
            {
                return IsNewer(this._latest, this.CurrentVersion) && this._authorizedFiles is { Count: > 0 } && this._filesUrl is not null && !string.IsNullOrEmpty(this._updateToken);
            }
        }
    }

    private const string NotNewerProblem = "is not newer than the installed";

    private string SettingsFile => Path.Combine(this._saveDir, HostSettingsStore.FileName);

    /// <summary>Gets the version of this HNMO folder (version.json), or the program's own.</summary>
    public string CurrentVersion => ReadVersion(this._root) ?? typeof(HnmoUpdater).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

    /// <summary>Returns <c>true</c> when <paramref name="root"/> uses the tidy 1.1.0 layout (<c>app/</c> + <c>HNMO Server.exe</c>).</summary>
    internal static bool IsTidyLayout(string root) =>
        File.Exists(Path.Combine(root, "HNMO Server.exe"))
        || File.Exists(Path.Combine(root, "app", "manifest.json"))
        || File.Exists(Path.Combine(root, "app", "version.json"));

    /// <summary>Resolves the HNMO root folder from <see cref="AppContext.BaseDirectory"/> (handles both <c>&lt;root&gt;/web/</c> and tidy <c>&lt;root&gt;/app/web/</c>).</summary>
    internal static string ResolveRootFromWebBaseDirectory(string baseDir)
    {
        var parent = Path.GetFullPath(Path.Combine(baseDir, ".."));
        var grandParent = Path.GetFullPath(Path.Combine(parent, ".."));
        if (string.Equals(Path.GetFileName(parent.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)), "app", StringComparison.OrdinalIgnoreCase)
            && IsTidyLayout(grandParent))
        {
            return grandParent;
        }

        return parent;
    }

    /// <summary>Returns <c>true</c> when <paramref name="manifest"/> targets the tidy 1.1.0 layout (<c>app/</c> or <c>HNMO Server.exe</c>).</summary>
    internal static bool IsTidyManifest(UpdateManifest manifest) =>
        manifest.Files.Any(f =>
            f.Path.StartsWith("app/", StringComparison.OrdinalIgnoreCase)
            || string.Equals(f.Path, "HNMO Server.exe", StringComparison.OrdinalIgnoreCase));

    internal static bool IsTidyManifestFile(string? manifestPath)
    {
        if (string.IsNullOrWhiteSpace(manifestPath) || !File.Exists(manifestPath))
        {
            return false;
        }

        try
        {
            var parsed = JsonSerializer.Deserialize<UpdateManifest>(File.ReadAllText(manifestPath));
            return parsed is not null && IsTidyManifest(parsed);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>
    /// Resolves the persistent data directory (<c>save/</c> or <c>data/</c>) without ever doubling or moving
    /// an existing <c>save/</c> folder during an old-to-new transition.
    /// </summary>
    internal static string ResolveDataDir(string root)
    {
        var save = Path.Combine(root, "save");
        if (Directory.Exists(save))
        {
            return save;
        }

        return IsTidyLayout(root) ? Path.Combine(root, "data") : save;
    }

    /// <summary>Resolves the default persistent data directory relative to <see cref="AppContext.BaseDirectory"/> for CLI commands.</summary>
    internal static string DefaultDataDirFromBaseDirectory()
    {
        foreach (var candidate in new[]
        {
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..")),
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..")),
        })
        {
            var save = Path.Combine(candidate, "save");
            if (Directory.Exists(save))
            {
                return save;
            }

            if (IsTidyLayout(candidate))
            {
                return Path.Combine(candidate, "data");
            }
        }

        return Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "save"));
    }

    /// <summary>Resolves the installed <c>manifest.json</c> path (<c>app/manifest.json</c> in tidy layout, else <c>manifest.json</c>).</summary>
    internal static string ResolveInstalledManifestPath(string root)
    {
        var tidy = Path.Combine(root, "app", "manifest.json");
        return File.Exists(tidy) ? tidy : Path.Combine(root, "manifest.json");
    }

    /// <summary>Resolves the installed <c>manifest.json.sig</c> path (<c>app/manifest.json.sig</c> in tidy layout, else <c>manifest.json.sig</c>).</summary>
    internal static string ResolveInstalledSignaturePath(string root)
    {
        var tidy = Path.Combine(root, "app", SignatureFileName);
        return File.Exists(tidy) ? tidy : Path.Combine(root, SignatureFileName);
    }

    /// <summary>Resolves the installed <c>version.json</c> path (<c>app/version.json</c> in tidy layout, else <c>version.json</c>).</summary>
    internal static string ResolveInstalledVersionPath(string root)
    {
        var tidy = Path.Combine(root, "app", "version.json");
        return File.Exists(tidy) ? tidy : Path.Combine(root, "version.json");
    }

    /// <summary>Gets a value indicating whether this is an HNMO folder that can update itself (it has a manifest).</summary>
    public bool CanUpdate => File.Exists(ResolveInstalledManifestPath(this._root));

    /// <summary>
    /// Gets a value indicating whether this folder accepts only signed updates: it was installed from a signed release (it
    /// has manifest.json.sig, valid or not) or its manifest says it is an official release. Decided from the folder only,
    /// never from what the hub says.
    /// </summary>
    public bool RequiresSignedUpdates
    {
        get
        {
            if (File.Exists(ResolveInstalledSignaturePath(this._root)))
            {
                return true;
            }

            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllBytes(ResolveInstalledManifestPath(this._root)));
                return doc.RootElement.TryGetProperty("channel", out var channel) && channel.ValueKind == JsonValueKind.String && channel.GetString() == "official";
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
            {
                return false;
            }
        }
    }

    /// <summary>The version of an HNMO folder (version.json), if it has one.</summary>
    /// <param name="root">The folder.</param>
    /// <returns>The version.</returns>
    public static string? ReadVersion(string root)
    {
        try
        {
            var file = ResolveInstalledVersionPath(root);
            if (!File.Exists(file))
            {
                return null;
            }

            using var document = JsonDocument.Parse(File.ReadAllText(file));
            return document.RootElement.TryGetProperty("version", out var version) ? version.GetString() : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            return null;
        }
    }

    /// <summary>Whether a version is newer than another (1.0.10 &gt; 1.0.9).</summary>
    /// <param name="candidate">The offered version.</param>
    /// <param name="current">The running one.</param>
    /// <returns><c>true</c>, if newer.</returns>
    public static bool IsNewer(string? candidate, string current) =>
        Version.TryParse(candidate, out var a) && Version.TryParse(current, out var b) && a > b;

    /// <summary>Works out what changes from one manifest to the next.</summary>
    /// <param name="installed">The installed version's manifest.</param>
    /// <param name="next">The new version's manifest.</param>
    /// <returns>The files to put in place and the paths to take away.</returns>
    /// <remarks>A file whose hash stays but whose size or executable flag changes is put in place again too.</remarks>
    public static (List<UpdateFile> Copies, List<string> Removes) Diff(UpdateManifest installed, UpdateManifest next)
    {
        var have = installed.Files.GroupBy(f => f.Path, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Last(), StringComparer.Ordinal);
        var copies = next.Files.Where(f => !have.TryGetValue(f.Path, out var old)
            || !string.Equals(old.Sha256, f.Sha256, StringComparison.OrdinalIgnoreCase)
            || old.Size != f.Size
            || old.Exec != f.Exec).ToList();
        var wanted = next.Files.Select(f => f.Path).ToHashSet(StringComparer.Ordinal);
        var removes = installed.Files.Select(f => f.Path).Where(p => !wanted.Contains(p)).ToList();
        return (copies, removes);
    }

    /// <summary>A path of a manifest is inside the HNMO folder and not in its save folder.</summary>
    /// <param name="root">The HNMO folder.</param>
    /// <param name="relative">The manifest's path.</param>
    /// <returns>The full path, or <c>null</c> for one that would leave the folder or touch the save game.</returns>
    public static string? SafePath(string root, string relative)
        => SafePath(root, relative, protectTidyData: IsTidyLayout(root));

    /// <summary>A path of a manifest is inside the HNMO folder and not in its protected data folders.</summary>
    /// <param name="root">The HNMO folder.</param>
    /// <param name="relative">The manifest's path.</param>
    /// <param name="protectTidyData">Whether to protect tidy server subfolders under <c>data/</c> (<c>pgdata</c>, <c>backups</c>, <c>updates</c>, <c>logs</c>, <c>config</c>); <c>data/packs</c> remains updatable.</param>
    /// <returns>The full path, or <c>null</c> for one that would leave the folder or touch protected data.</returns>
    public static string? SafePath(string root, string relative, bool protectTidyData)
    {
        // Drive, UNC, alternate data streams, backslashes, '..', device names and the save folder (any letter case) are
        // refused by UpdatePaths before the path is ever combined with the folder.
        if (string.IsNullOrWhiteSpace(relative) || UpdatePaths.Problem(relative) is not null || Path.IsPathRooted(relative))
        {
            return null;
        }

        var full = Path.GetFullPath(Path.Combine(root, relative));
        var rootFull = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var save = rootFull + "save" + Path.DirectorySeparatorChar;
        var saveExact = rootFull + "save";
        if (!full.StartsWith(rootFull, StringComparison.Ordinal)
            || full.StartsWith(save, StringComparison.OrdinalIgnoreCase)
            || string.Equals(full, saveExact, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (protectTidyData && IsProtectedDataPath(rootFull, full))
        {
            return null;
        }

        return full;
    }

    internal static bool IsProtectedDataPath(string rootFull, string fullPath)
    {
        var dataExact = rootFull + "data";
        if (string.Equals(fullPath, dataExact, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var dataPrefix = dataExact + Path.DirectorySeparatorChar;
        if (!fullPath.StartsWith(dataPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var rest = fullPath[dataPrefix.Length..].TrimEnd(Path.DirectorySeparatorChar);
        var sepIndex = rest.IndexOf(Path.DirectorySeparatorChar);
        var firstSegment = sepIndex >= 0 ? rest[..sepIndex] : rest;
        // Everything under data/ except data/packs/... (and the data/packs directory itself) is protected.
        return !string.Equals(firstSegment, "packs", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The state for the admin panel; asks the hub for the offered version when asked to.</summary>
    /// <param name="check">Whether to ask the hub now.</param>
    /// <param name="cancellationToken">The cancellation.</param>
    /// <returns>The state.</returns>
    public async Task<UpdateStatus> StatusAsync(bool check, CancellationToken cancellationToken)
    {
        if (check && this._state is "idle" or "failed" or "done" or "rolled-back")
        {
            await this.CheckAsync(cancellationToken).ConfigureAwait(false);
        }

        lock (this._gate)
        {
            // The installer writes its result after it started the new version (which read the file at its start then):
            // a newer result replaces the one this process started with, unless an update is running here.
            if (this._state is not ("downloading" or "installing"))
            {
                this.ReadLastResult();
            }

            var message = this._message;
            var messageKey = this._messageKey;
            if (string.Equals(this._state, "done", StringComparison.Ordinal))
            {
                (message, messageKey) = ResolveDoneResultForStatus(this.CurrentVersion, message, messageKey, WorldDataMoveState.Read(this._saveDir));
            }
            else
            {
                messageKey ??= this.LastCheck.Kind == "refused" ? "hubRefused" : null;
            }

            return new UpdateStatus(this.CurrentVersion, this._latest, this._notes, IsNewer(this._latest, this.CurrentVersion), this._state, this._percent, message, this._downloadBytes, this._changedFiles, PackageBuildInfo.Read(this._root), PackageBuildInfo.Running, this._latest is null ? null : this._availableBuild, this._offerProblem, this._latest is not null && this._signedOffer is not null, this._planned, this._downloadedBytes, this.LastCheck.Kind is "unreachable" or "refused" or "paused", messageKey, this._latest is not null && this._testVersion);
        }
    }

    /// <summary>Gets or sets whether the emergency lock holds (set by the launcher).</summary>
    internal Func<bool>? IsHostLocked { get; set; }

    /// <summary>Starts the update in the background (download, backup, then the copy installs it).</summary>
    /// <param name="stopHnmo">Stops HNMO (the game, the database, this program) once the copy waits for it.</param>
    /// <returns>Whether it started, and why not.</returns>
    public (bool Ok, string Message) Start(Func<Task> stopHnmo)
    {
        lock (this._gate)
        {
            if (!this.CanUpdate)
            {
                return (false, "This HNMO folder can't update itself (no manifest.json): download the whole folder.");
            }

            if (this._state is "downloading" or "installing")
            {
                return (false, "An update is already running.");
            }

            if (this.IsBackupRestoreActive())
            {
                return (false, "Cannot start an update while a backup restore is in progress. Try again once the restore completes. / Không thể cập nhật trong khi đang khôi phục bản sao lưu.");
            }

            // Asked before HNMO stops: it goes on with the settings it last read, but no version starts with a damaged file.
            if (HostSettingsStore.IsUnreadable(this.SettingsFile))
            {
                return (false, HostSettingsUnreadableException.Both);
            }

            if (ControlOperations.IsBackupInProgress)
            {
                return (false, "Cannot start an update while a backup is in progress. Try again once the backup completes. / Không thể cập nhật trong khi đang sao lưu.");
            }

            if (this.IsHostLocked?.Invoke() ?? false)
            {
                // The new version counts as good once its games run, which the lock prevents: it would only be taken back.
                return (false, "HNMO is locked (emergency lock). Unlock it with Start, then update. / HNMO đang bị khóa khẩn cấp. Hãy mở khóa bằng nút Bật rồi cập nhật.");
            }

            if (!IsNewer(this._latest, this.CurrentVersion)
                || this._authorizedFiles is not { Count: > 0 }
                || this._filesUrl is null
                || string.IsNullOrEmpty(this._updateToken))
            {
                return (false, "No newer version is offered.");
            }

            this._state = "downloading";
            this._percent = 0;
            this.ResetDownloadProgress();
            this._message = null;
            this._messageKey = null;
        }

        _ = Task.Run(() => this.RunAsync(stopHnmo));
        return (true, "The update started.");
    }

    /// <summary>
    /// A new download starts with no plan yet: until the installed files are checked against the release, the counts are
    /// unknown, and the admin page says it is preparing instead of showing "0 changed files (0 MB)".
    /// </summary>
    private void ResetDownloadProgress()
    {
        this._planned = false;
        this._changedFiles = 0;
        this._downloadBytes = 0;
        this._downloadedBytes = 0;
    }

    private void ClearAuthorizedOffer(string? problem = null)
    {
        lock (this._gate)
        {
            this._latest = null;
            this._notes = null;
            this._filesUrl = null;
            this._updateToken = null;
            this._authorizedFiles = null;
            this._availableBuild = null;
            this._signedOffer = null;
            this._signedOfferSignature = null;
            this._offerProblem = problem;
            this._testVersion = false;
        }
    }

    private void ResetTransientFailedState()
    {
        lock (this._gate)
        {
            if (this._state == "failed")
            {
                this._state = "idle";
                this._message = null;
            this._messageKey = null;
            }
        }
    }

    /// <summary>Asks as a free host, after the hub refused this licence. It has its own ten seconds.</summary>
    /// <returns>The answer; <c>null</c> when there is none, so the host sees the refusal and not "unreachable".</returns>
    private async Task<HttpResponseMessage?> AskAsFreeHostAsync(string url, object request, CancellationToken cancellationToken)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            var response = await this._clients.CreateClient().PostAsJsonAsync(url, request, timeout.Token).ConfigureAwait(false);
            if ((int)response.StatusCode < 500)
            {
                return response;
            }

            response.Dispose();
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            // The refusal stands.
        }

        return null;
    }

    /// <summary>Refuses an offer: nothing of it is kept, and the host sees why.</summary>
    /// <param name="problem">Why.</param>
    private void RefuseOffer(string problem)
    {
        var message = $"The offered update was refused: {problem}. HNMO stays on the installed version.";
        this.ClearAuthorizedOffer(message);
        this.LastCheck = ("invalid", message);
        this._logger.LogWarning("HNMO update check: {Message}", message);
    }

    /// <summary>
    /// Checks an offer's signed manifest: signature, schema, version, target, paths, and that the hub's file list and build
    /// metadata are the signed ones.
    /// </summary>
    /// <returns>The signed manifest, or <c>null</c> with the problem.</returns>
    private ParsedManifest? CheckSignedOffer(byte[] manifest, byte[] signature, string manifestVersion, List<UpdateFile> hubFiles, JsonElement root, out string? problem)
    {
        problem = this._trust.CheckSignature(manifest, signature);
        if (problem is not null)
        {
            return null;
        }

        var signed = ParsedManifest.TryParse(manifest, out problem);
        if (signed is null)
        {
            return null;
        }

        if (signed.Version != manifestVersion)
        {
            problem = $"the hub offers {manifestVersion} but the signed manifest is for {signed.Version}";
            return null;
        }

        if (!IsNewer(signed.Version, this.CurrentVersion))
        {
            problem = $"the signed release {signed.Version} {NotNewerProblem} {this.CurrentVersion} (no downgrade or replay)";
            return null;
        }

        if (signed.PackageTarget is null || signed.Platform is null || signed.Architecture is null)
        {
            problem = "the signed manifest names no package target";
            return null;
        }

        // A folder keeps its package target. The one exception (I7): a portable folder (every system's runtime) may move to
        // the per-OS package of the computer it runs on; the files only the other systems need are then taken away by the
        // plan like any other removed file (backed up, put back when the new version doesn't start).
        var installedTarget = PackageBuildInfo.Read(this._root).PackageTarget;
        if (installedTarget is not null && !string.Equals(installedTarget, signed.PackageTarget, StringComparison.Ordinal))
        {
            var hostTarget = CurrentHostTarget();
            if (installedTarget != "portable" || !string.Equals(signed.PackageTarget, hostTarget, StringComparison.Ordinal))
            {
                problem = installedTarget == "portable"
                    ? $"the signed release is for {signed.PackageTarget}, this folder is portable and this computer needs {hostTarget}"
                    : $"the signed release is for {signed.PackageTarget}, this folder is {installedTarget}";
                return null;
            }
        }

        if (!UpdatePaths.FitsThisComputer(signed.Platform, signed.Architecture))
        {
            problem = $"the signed release is for {signed.Platform} {signed.Architecture}, not this computer";
            return null;
        }

        if (this.RequiresSignedUpdates && signed.Channel != "official" && ReadInstalledChannel(this._root) == "official")
        {
            problem = "an official installation only takes official releases";
            return null;
        }

        var bySigned = signed.Files.ToDictionary(f => f.Path, StringComparer.Ordinal);
        if (hubFiles.Count != signed.Files.Count || hubFiles.Any(f => !bySigned.TryGetValue(f.Path, out var s)
            || !string.Equals(s.Sha256, f.Sha256, StringComparison.OrdinalIgnoreCase) || s.Size != f.Size || s.Exec != f.Exec))
        {
            problem = "the hub's file list differs from the signed manifest";
            return null;
        }

        if (root.TryGetProperty("buildMetadata", out var hubMeta))
        {
            var hubNode = JsonNode.Parse(hubMeta.GetRawText());
            if (!JsonNode.DeepEquals(hubNode, signed.BuildMetadata))
            {
                problem = "the hub's build information differs from the signed manifest";
                return null;
            }
        }

        return signed;
    }

    private static string? ReadInstalledChannel(string root)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllBytes(ResolveInstalledManifestPath(root)));
            return doc.RootElement.TryGetProperty("channel", out var channel) && channel.ValueKind == JsonValueKind.String ? channel.GetString() : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Whether a download address is HTTPS (or plain HTTP to this computer, for a local test hub).</summary>
    /// <param name="address">The address.</param>
    /// <returns><c>true</c> if allowed.</returns>
    internal static bool IsAllowedDownloadBase(string address) =>
        Uri.TryCreate(address, UriKind.Absolute, out var uri)
        && string.IsNullOrEmpty(uri.UserInfo)
        && (uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback));

    internal string? ReadLicenceText()
    {
        var serverDir = Path.Combine(this._root, "server");
        var settingsPath = HostSettingsStore.ResolveDefaultPath(Directory.Exists(serverDir) ? serverDir : this._root);
        var hostSettings = HostSettingsStore.TryLoad(settingsPath);
        if (Path.GetDirectoryName(settingsPath) is { } saveDir
            && FolderLicenceFiles.ReadStored(Path.Combine(saveDir, HubFolderLimits.StateFileName)) is { } stored)
        {
            return stored;
        }

        // The server program hasn't taken the file of an earlier version over yet.
        var found = FolderLicenceFiles.OldFiles(this._root, serverDir, hostSettings?.LicenseFilePath).FirstOrDefault(File.Exists);
        return found is null ? null : File.ReadAllText(found);
    }

    internal string ReadBuildStamp()
    {
        try
        {
            var manifest = ResolveInstalledManifestPath(this._root);
            if (File.Exists(manifest))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(manifest));
                if (doc.RootElement.TryGetProperty("build", out var b) && b.ValueKind == JsonValueKind.String && b.GetString() is { Length: > 0 } stamp)
                {
                    return stamp;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            // fall back to .hnmo-build
        }

        var marker = Path.Combine(this._root, "web", "wwwroot", ".hnmo-build");
        return File.Exists(marker) ? File.ReadAllText(marker).Trim() : string.Empty;
    }

    internal static string ReadLicenceId(string licenceText)
    {
        try
        {
            using var outer = JsonDocument.Parse(licenceText);
            var payload = Convert.FromBase64String(outer.RootElement.GetProperty("payload").GetString() ?? string.Empty);
            using var body = JsonDocument.Parse(payload);
            return body.RootElement.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String ? id.GetString() ?? string.Empty : string.Empty;
        }
        catch (Exception ex) when (ex is JsonException or FormatException or KeyNotFoundException or InvalidOperationException)
        {
            return string.Empty;
        }
    }

    /// <summary>
    /// Keeps the hub's switch for the licence's folder limit (<c>limits.enforce</c>, missing: off) in the folder's shared
    /// state file, where the server programs read it: from any answer of the hub, and from a refusal that is the hub's JSON.
    /// </summary>
    /// <param name="status">The answer's status.</param>
    /// <param name="answer">The answer's text.</param>
    private void RememberFolderLimits(HttpStatusCode status, string answer, DateTimeOffset? trustedServerUtc = null)
    {
        bool? enforce = null;
        var parsedObject = false;
        try
        {
            using var document = JsonDocument.Parse(answer);
            if (document.RootElement.ValueKind == JsonValueKind.Object)
            {
                parsedObject = true;
                enforce = HubFolderLimits.EnforceOf(document.RootElement);
            }
        }
        catch (JsonException)
        {
            // not the hub's JSON
        }

        if (parsedObject && ((int)status is >= 200 and < 300 || (enforce is not null && status is HttpStatusCode.Forbidden or HttpStatusCode.NotFound)))
        {
            HubFolderLimits.Remember(Path.Combine(this._saveDir, HubFolderLimits.StateFileName), enforce == true, DateTime.UtcNow);
        }

        this.RememberFeaturePolicy(status, answer, trustedServerUtc);
    }

    internal void RememberFeaturePolicy(HttpStatusCode status, string answer, DateTimeOffset? trustedServerUtc = null)
    {
        if (string.IsNullOrWhiteSpace(answer)
            || !((int)status is >= 200 and < 300 || status is HttpStatusCode.Forbidden or HttpStatusCode.NotFound))
        {
            return;
        }

        JsonNode? parsed;
        try
        {
            parsed = JsonNode.Parse(answer);
        }
        catch (JsonException)
        {
            return;
        }

        if (parsed?["featurePolicy"] is not JsonObject)
        {
            return;
        }

        var machineId = (this._machineIdProvider ?? (() => HostMachineIdentity.MachineId))();
        var legacyMachineId = (this._legacyMachineIdProvider ?? (() => HostMachineIdentity.LegacyMachineId))();
        var stateFile = Path.Combine(this._saveDir, HubFolderLimits.StateFileName);
        var nowUtc = DateTimeOffset.UtcNow;

        var policyAccepted = false;
        var replaced = false;
        using (SharedStateFile.Lock(stateFile))
        {
            JsonObject stateObj;
            try
            {
                stateObj = File.Exists(stateFile)
                    ? (JsonNode.Parse(File.ReadAllText(stateFile)) as JsonObject ?? new JsonObject())
                    : new JsonObject();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Transient read/lock error: never overwrite existing host/account/policy state.
                this._logger.LogWarning(ex, "Skipping feature policy persistence because {File} could not be read.", stateFile);
                return;
            }
            catch (JsonException ex)
            {
                this._logger.LogWarning(ex, "Feature policy state file {File} is corrupted; only updating if a verified policy is accepted.", stateFile);
                stateObj = new JsonObject();
            }

            // Keep PascalCase JSON property names aligned with HNMO.GameLogic.DeveloperHubState.
            var revNode = stateObj["FeaturePolicyRevision"] ?? stateObj["featurePolicyRevision"];
            var persistedRevision = revNode is JsonValue revVal && revVal.TryGetValue<long>(out var rev) ? rev : 0L;
            var persistedIssuedAt = (stateObj["FeaturePolicyIssuedAtUtc"] ?? stateObj["featurePolicyIssuedAtUtc"])?.GetValue<string?>();
            var persistedHw = (stateObj["FeaturePolicyClockHighWaterUtc"] ?? stateObj["featurePolicyClockHighWaterUtc"])?.GetValue<string?>();

            policyAccepted = HNMO.Integrity.SignedFeaturePolicyEvaluator.TryProcessHubResponse(
                    parsed,
                    machineId,
                    legacyMachineId,
                    nowUtc,
                    persistedRevision,
                    persistedIssuedAt,
                    persistedHw,
                    out var acceptedPolicy,
                    out var acceptedClaims,
                    out var acceptedRevision,
                    out var acceptedIssuedAtIso,
                    out var nextClockHighWaterIso,
                    out var acceptedReceivedIso,
                    overridePublicKeyPem: null,
                    trustedServerUtc: trustedServerUtc);
            if (policyAccepted)
            {
                stateObj["FeaturePolicy"] = acceptedPolicy;
                stateObj["FeaturePolicyRevision"] = acceptedRevision;
                stateObj["FeaturePolicyIssuedAtUtc"] = acceptedIssuedAtIso;
                stateObj["FeaturePolicyReceivedUtc"] = acceptedReceivedIso;
                stateObj["LastVerifiedGlobalDisable"] = JsonSerializer.SerializeToNode(acceptedClaims?.GlobalDisable ?? []);
                stateObj["LastVerifiedDisabledFeatures"] = JsonSerializer.SerializeToNode(acceptedClaims?.DisabledFeatures ?? []);
                stateObj["LastVerifiedSeasonSwitches"] = JsonSerializer.SerializeToNode(acceptedClaims?.SeasonSwitches ?? []);
                stateObj.Remove("featurePolicy");
                stateObj.Remove("featurePolicyRevision");
                stateObj.Remove("featurePolicyIssuedAtUtc");
                stateObj.Remove("featurePolicyReceivedUtc");
                stateObj.Remove("lastVerifiedGlobalDisable");
                stateObj.Remove("lastVerifiedDisabledFeatures");
                stateObj.Remove("lastVerifiedSeasonSwitches");
            }

            if (nextClockHighWaterIso is not null)
            {
                stateObj["FeaturePolicyClockHighWaterUtc"] = nextClockHighWaterIso;
                stateObj.Remove("featurePolicyClockHighWaterUtc");
            }

            if (!policyAccepted && nextClockHighWaterIso is null)
            {
                return;
            }

            try
            {
                SharedStateFile.Replace(stateFile, stateObj.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
                replaced = true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Non-fatal: next Hub check retries.
            }
        }

        if (policyAccepted && replaced)
        {
            this.OnFeaturePolicyUpdated?.Invoke();
        }
    }

    private async Task CheckAsync(CancellationToken cancellationToken)
    {
        var url = DeveloperHubAddress.UpdateCheck;
        if (url.Length == 0)
        {
            this.ClearAuthorizedOffer();
            this.LastCheck = ("unreachable", "update checks are off on this server");
            return;
        }

        // Without a licence file the folder asks as a free host (owner, 2026-11-27: the free build updates itself too).
        // The hub refuses a licence that is broken, another computer's or withdrawn: such a server runs as a free one,
        // and gets its updates as one too. Without them it could never get the version that repairs it.
        var licenceText = this.ReadLicenceText();
        var hasLicence = !string.IsNullOrWhiteSpace(licenceText);
        var machineId = (this._machineIdProvider ?? (() => HostMachineIdentity.MachineId))();
        var legacyMachineId = (this._legacyMachineIdProvider ?? (() => HostMachineIdentity.LegacyMachineId))();
        var target = CurrentHostTarget();
        var hostLink = TunnelEndpoints.ReadSignedHostReceipt(this._saveDir);
        var freeRequest = BuildUpdateCheckBody(machineId, legacyMachineId, this.ReadBuildStamp(), target, licenceId: null, licenceB64: null, hostLink, this.CurrentVersion);
        var requestBody = hasLicence
            ? BuildUpdateCheckBody(
                machineId,
                legacyMachineId,
                this.ReadBuildStamp(),
                target,
                ReadLicenceId(licenceText!),
                Convert.ToBase64String(Encoding.UTF8.GetBytes(licenceText!)),
                hostLink,
                this.CurrentVersion)
            : freeRequest;

        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            using var firstResponse = await this._clients.CreateClient().PostAsJsonAsync(url, requestBody, timeout.Token).ConfigureAwait(false);
            var answer = await firstResponse.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);

            // What the hub says about folders and features belongs to the licence, not to the second question.
            this.RememberFolderLimits(firstResponse.StatusCode, answer, firstResponse.Headers.Date);
            var refusal = firstResponse.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound ? HubRefusal(firstResponse.StatusCode, answer) : null;
            using var secondResponse = refusal is not null && hasLicence
                ? await this.AskAsFreeHostAsync(url, freeRequest, cancellationToken).ConfigureAwait(false)
                : null;
            var response = secondResponse ?? firstResponse;
            if (secondResponse is not null)
            {
                answer = await secondResponse.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            }

            if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound)
            {
                this.ClearAuthorizedOffer();
                this.LastCheck = ("refused", refusal ?? HubRefusal(response.StatusCode, answer));
                return;
            }

            response.EnsureSuccessStatusCode();
            using var document = JsonDocument.Parse(answer);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                this.ClearAuthorizedOffer();
                this.LastCheck = ("none", "the hub offers no update");
                return;
            }

            if (root.TryGetProperty("available", out var availableProp) && availableProp.ValueKind == JsonValueKind.False)
            {
                this.ClearAuthorizedOffer();
                this.ResetTransientFailedState();
                this.LastCheck = ("paused", "auto-updates are paused by the hub");
                return;
            }

            string? Text(string name) => root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
            var manifestVersion = Text("manifestVersion");
            var downloadBase = Text("downloadBase");
            var token = Text("token");
            if (string.IsNullOrWhiteSpace(manifestVersion)
                || string.IsNullOrWhiteSpace(downloadBase)
                || string.IsNullOrWhiteSpace(token)
                || !root.TryGetProperty("files", out var filesEl)
                || filesEl.ValueKind != JsonValueKind.Array)
            {
                this.ClearAuthorizedOffer();
                this.LastCheck = ("none", "the hub offers no update");
                return;
            }

            var files = new List<UpdateFile>();
            foreach (var item in filesEl.EnumerateArray())
            {
                var path = item.TryGetProperty("path", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
                var sha = item.TryGetProperty("sha256", out var s) && s.ValueKind == JsonValueKind.String ? s.GetString() : null;
                if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(sha) || SafePath(this._root, path, protectTidyData: false) is null)
                {
                    this.RefuseOffer($"the offer names an unsafe file path ({UpdatePaths.Problem(path) ?? "outside the folder"})");
                    return;
                }

                var size = item.TryGetProperty("size", out var sz) && sz.ValueKind == JsonValueKind.Number ? sz.GetInt64() : 0;
                var exec = item.TryGetProperty("exec", out var ex) && ex.ValueKind == JsonValueKind.True;
                files.Add(new UpdateFile(path, size, sha, exec));
            }

            if (files.Count == 0)
            {
                this.ClearAuthorizedOffer();
                this.LastCheck = ("none", "the hub offers no update");
                return;
            }

            var offerManifest = new UpdateManifest(string.Empty, null, files);
            var protectOfferData = IsTidyLayout(this._root) || IsTidyManifest(offerManifest);
            if (protectOfferData && files.Any(f => SafePath(this._root, f.Path, protectTidyData: true) is null))
            {
                this.RefuseOffer("the offer names a protected server data path");
                return;
            }

            if (UpdatePaths.CheckFiles(files) is { } fileProblem)
            {
                this.RefuseOffer(fileProblem);
                return;
            }

            if (!IsAllowedDownloadBase(downloadBase))
            {
                this.RefuseOffer("the download address is not HTTPS");
                return;
            }

            var normalizedBase = downloadBase.TrimEnd('/');

            // The signed manifest (its exact bytes and manifest.json.sig, base64): checked here, before Update can start. A
            // signed offer that fails is refused, never taken as an unsigned one; an unsigned offer is refused by a folder
            // installed from a signed release.
            var signedText = Text("signedManifest");
            var signatureText = Text("manifestSignature");
            ParsedManifest? signed = null;
            byte[]? signature = null;
            if (signedText is not null || signatureText is not null)
            {
                byte[] manifestBytes;
                try
                {
                    manifestBytes = Convert.FromBase64String(signedText ?? string.Empty);
                    signature = Convert.FromBase64String(signatureText ?? string.Empty);
                }
                catch (FormatException)
                {
                    this.RefuseOffer("the signed manifest can't be read");
                    return;
                }

                signed = this.CheckSignedOffer(manifestBytes, signature, manifestVersion, files, root, out var problem);
                if (signed is null)
                {
                    if (problem is not null && problem.Contains(NotNewerProblem, StringComparison.Ordinal))
                    {
                        // A good release, only not a newer one: never installed, and no problem to show. This HNMO is the newest.
                        this.ClearAuthorizedOffer();
                        this.LastCheck = ("none", problem);
                        this._logger.LogInformation("HNMO update check: {Message}; nothing to install.", problem);
                        return;
                    }

                    this.RefuseOffer(problem ?? "the signed manifest is invalid");
                    return;
                }

                files = signed.Files;
            }
            else if (this.RequiresSignedUpdates)
            {
                this.RefuseOffer("it is not signed, and this HNMO was installed from a signed release");
                return;
            }

            // The offered build (buildMetadata): from the signed manifest when there is one (the hub's copy was checked equal
            // above), else as the hub names it. Shown only, never used to decide.
            PackageBuildInfo? availableBuild = null;
            if (signed?.BuildMetadata is { } signedMeta)
            {
                using var metaDoc = JsonDocument.Parse(signedMeta.ToJsonString());
                availableBuild = PackageBuildInfo.FromMetadata(metaDoc.RootElement, manifestVersion, signed.Build);
            }
            else if (signed is null && root.TryGetProperty("buildMetadata", out var offeredBuild))
            {
                availableBuild = PackageBuildInfo.FromMetadata(offeredBuild, manifestVersion, null);
            }

            var testVersion = root.TryGetProperty("testVersion", out var tv) && tv.ValueKind == JsonValueKind.True;

            lock (this._gate)
            {
                this._availableBuild = availableBuild;
                this._latest = manifestVersion;
                this._notes = Text("notes");
                this._filesUrl = normalizedBase;
                this._updateToken = token;
                this._authorizedFiles = files;
                this._signedOffer = signed;
                this._signedOfferSignature = signature;
                this._offerProblem = null;
                this._testVersion = testVersion;
            }

            this.LastCheck = ("offered", manifestVersion);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException)
        {
            this.ClearAuthorizedOffer();
            this.LastCheck = ("unreachable", ex.Message);
            this._logger.LogInformation("HNMO update check: the hub can't be reached ({Message}); staying on current files.", ex.Message);
        }
    }

    internal static System.Text.Json.Nodes.JsonObject BuildUpdateCheckBody(
        string machineId,
        string legacyMachineId,
        string buildStamp,
        string target,
        string? licenceId,
        string? licenceB64,
        HostAccountLinkState? hostLink,
        string? currentVersion)
    {
        var body = new System.Text.Json.Nodes.JsonObject
        {
            ["machineId"] = machineId,
            ["legacyMachineId"] = legacyMachineId,
            ["buildStamp"] = buildStamp,
            ["target"] = target,
        };
        if (licenceId is not null && licenceB64 is not null)
        {
            body["licenceId"] = licenceId;
            body["licence"] = licenceB64;
        }

        if (hostLink is { Payload.Length: > 0, Signature.Length: > 0 })
        {
            var linkObj = new System.Text.Json.Nodes.JsonObject
            {
                ["payload"] = hostLink.Payload,
                ["signature"] = hostLink.Signature,
            };
            if (!string.IsNullOrWhiteSpace(hostLink.KeyId))
            {
                linkObj["keyId"] = hostLink.KeyId;
            }

            body["hostLink"] = linkObj;
            if (!string.IsNullOrWhiteSpace(currentVersion))
            {
                body["version"] = currentVersion.Trim();
            }
        }

        return body;
    }

    /// <summary>The hub's refusal as text: its HTTP status and, when it answered JSON, its error code.</summary>
    private static string HubRefusal(HttpStatusCode status, string answer)
    {
        try
        {
            using var document = JsonDocument.Parse(answer);
            if (document.RootElement.ValueKind == JsonValueKind.Object && document.RootElement.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.String)
            {
                return $"HTTP {(int)status} {error.GetString()}";
            }
        }
        catch (JsonException)
        {
            // not the hub's JSON
        }

        return $"HTTP {(int)status}";
    }

    /// <summary>
    /// Downloads the offered update into save/updates/&lt;version&gt;/files and checks every file, without a backup, a plan
    /// or a stop (the host update flow, before its in-game countdown). <see cref="Start"/> then finds the files in place.
    /// </summary>
    /// <param name="cancellationToken">The cancellation.</param>
    /// <returns>Whether it is downloaded, and why not.</returns>
    public async Task<(bool Ok, string Message)> PrefetchAsync(CancellationToken cancellationToken)
    {
        (UpdateManifest Next, string FilesUrl, string Token, ParsedManifest? Signed, byte[]? Signature)? offer;
        lock (this._gate)
        {
            if (!this.CanUpdate)
            {
                return (false, "This HNMO folder can't update itself (no manifest.json): download the whole folder.");
            }

            if (this._state is "downloading" or "installing")
            {
                return (false, "An update is already running.");
            }

            offer = this.TakeOffer();
            if (offer is null || !IsNewer(this._latest, this.CurrentVersion))
            {
                return (false, "No newer version is offered.");
            }

            this._state = "downloading";
            this._percent = 0;
            this.ResetDownloadProgress();
            this._message = "Downloading the update (it installs at the host's quiet time)";
            this._messageKey = "prefetching";
        }

        try
        {
            var http = this._clients.CreateClient(DownloadClientName);
            http.Timeout = TimeSpan.FromMinutes(30);
            await this.StagePlanAsync(http, offer.Value, skipBackup: true, cancellationToken, downloadOnly: true).ConfigureAwait(false);
            lock (this._gate)
            {
                this._state = "idle";
                this._percent = 0;
                this._message = "The update is downloaded; it installs at the host's quiet time.";
                this._messageKey = "prefetched";
            }

            return (true, "downloaded");
        }
        catch (Exception ex)
        {
            var safeDownloadFailure = ex is DownloadedFileException ? WrongFileMessage : "The update download failed; nothing was changed.";
            var safeDownloadFailureKey = ex is DownloadedFileException ? "wrongFile" : "downloadFailed";
            this._logger.LogWarning(ex, "HNMO update download failed; nothing was changed.");
            lock (this._gate)
            {
                this._state = "failed";
                this._message = safeDownloadFailure;
                this._messageKey = safeDownloadFailureKey;
            }

            return (false, safeDownloadFailure);
        }
    }

    internal async Task<UpdatePlan?> StageAuthorizedUpdateForTestAsync(CancellationToken cancellationToken = default)
    {
        var offer = this.TakeOffer();
        if (offer is null)
        {
            return null;
        }

        var http = this._clients.CreateClient(DownloadClientName);
        http.Timeout = TimeSpan.FromMinutes(30);
        return await this.StagePlanAsync(http, offer.Value, skipBackup: true, cancellationToken).ConfigureAwait(false);
    }

    private (UpdateManifest Next, string FilesUrl, string Token, ParsedManifest? Signed, byte[]? Signature)? TakeOffer()
    {
        lock (this._gate)
        {
            if (this._authorizedFiles is not { Count: > 0 } files || string.IsNullOrWhiteSpace(this._latest) || string.IsNullOrWhiteSpace(this._filesUrl) || string.IsNullOrWhiteSpace(this._updateToken))
            {
                return null;
            }

            var next = new UpdateManifest(this._latest, this._signedOffer?.Build ?? this.ReadBuildStamp(), files.ToList());
            return (next, this._filesUrl, this._updateToken, this._signedOffer, this._signedOfferSignature);
        }
    }

    private async Task<UpdatePlan?> StagePlanAsync(
        HttpClient http,
        (UpdateManifest Next, string FilesUrl, string Token, ParsedManifest? Signed, byte[]? Signature) offer,
        bool skipBackup,
        CancellationToken cancellationToken,
        bool downloadOnly = false)
    {
        var (next, filesUrl, bearerToken, signed, signature) = offer;
        var installed = JsonSerializer.Deserialize<UpdateManifest>(await File.ReadAllTextAsync(ResolveInstalledManifestPath(this._root), cancellationToken).ConfigureAwait(false))
            ?? throw new InvalidDataException("This folder's manifest.json can't be read.");
        var protectInstalled = IsTidyLayout(this._root) && IsTidyManifest(installed);
        var protectNext = IsTidyManifest(next) || IsTidyLayout(this._root);
        if (next.Files.Any(f => SafePath(this._root, f.Path, protectNext) is null) || installed.Files.Any(f => SafePath(this._root, f.Path, protectInstalled) is null))
        {
            throw new InvalidDataException("A manifest names a file outside the HNMO folder or in the save folder.");
        }

        if (UpdatePaths.CheckFiles(next.Files) is { } problem)
        {
            throw new InvalidDataException($"The offered manifest is invalid: {problem}.");
        }

        // An unchanged manifest entry doesn't prove the installed file is right: every file the new version keeps is checked
        // on disk (present, size, SHA-256); a missing or changed one is put in place again. Files that check out can serve as
        // the source of a copy (a file that only moved or only changed its executable flag is not downloaded).
        lock (this._gate)
        {
            this._message = "Checking the installed files";
            this._messageKey = "checkingFiles";
        }

        var (copies, removes) = Diff(installed, next);
        var copyPaths = copies.Select(c => c.Path).ToHashSet(StringComparer.Ordinal);
        var localByHash = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var installedByPath = installed.Files.GroupBy(f => f.Path, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Last(), StringComparer.Ordinal);
        foreach (var file in next.Files)
        {
            var known = installedByPath.TryGetValue(file.Path, out var old);
            if (known && copyPaths.Contains(file.Path) && !string.Equals(old!.Sha256, file.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                continue; // new content: fetched anyway
            }

            if (known && UpdatePaths.IsHostMutable(file.Path))
            {
                continue; // the host's own settings (the admin panel writes them): replaced only when a release changes them
            }

            var full = SafePath(this._root, file.Path, protectNext)!;
            var onDisk = known && File.Exists(full) && !UpdatePaths.GoesThroughLink(this._root, full)
                && new FileInfo(full).Length == old!.Size
                && string.Equals(await HashAsync(full).ConfigureAwait(false), old!.Sha256, StringComparison.OrdinalIgnoreCase);
            if (onDisk)
            {
                localByHash.TryAdd(old!.Sha256, full);
            }
            else if (copyPaths.Add(file.Path))
            {
                copies.Add(file);
            }
        }

        var staging = Path.Combine(this._saveDir, "updates", next.Version, "files");
        Directory.CreateDirectory(staging);
        var toFetch = copies.DistinctBy(c => c.Sha256, StringComparer.OrdinalIgnoreCase).ToList();
        var total = Math.Max(1, toFetch.Sum(c => c.Size));
        long done = 0;
        lock (this._gate)
        {
            this._changedFiles = copies.Count;
            this._downloadBytes = toFetch.Where(c => !localByHash.ContainsKey(c.Sha256)).Sum(c => c.Size);
            this._downloadedBytes = 0;
            this._planned = true;
            this._message = null;
            this._messageKey = null;
        }

        this._logger.LogInformation("HNMO update {From} → {To}: {Files} files to put in place ({Mb} MB), {Removed} to take away{Signed}.", installed.Version, next.Version, copies.Count, total / (1 << 20), removes.Count, signed is null ? " (unsigned offer)" : " (signed)");
        var machineId = (this._machineIdProvider ?? (() => HostMachineIdentity.MachineId))();
        foreach (var file in toFetch)
        {
            var target = Path.Combine(staging, file.Sha256.ToLowerInvariant());
            if (!await IsExpectedFileAsync(target, file).ConfigureAwait(false))
            {
                File.Delete(target);
                if (localByHash.TryGetValue(file.Sha256, out var local))
                {
                    File.Copy(local, target + ".part", true);
                    if (!await IsExpectedFileAsync(target + ".part", file).ConfigureAwait(false))
                    {
                        throw new InvalidDataException($"The installed copy of {file.Path} changed while it was read.");
                    }

                    File.Move(target + ".part", target, true);
                }
                else
                {
                    var fileUrl = filesUrl.EndsWith("/api/update-file", StringComparison.OrdinalIgnoreCase)
                        ? $"{filesUrl}?path={Uri.EscapeDataString(file.Path.Replace('\\', '/'))}"
                        : $"{filesUrl}/{file.Sha256.ToLowerInvariant()}";
                    await DownloadAsync(http, fileUrl, target, file.Sha256, signed is not null || file.Size > 0 ? file.Size : -1, bearerToken, machineId, cancellationToken).ConfigureAwait(false);
                    lock (this._gate)
                    {
                        this._downloadedBytes += file.Size;
                    }
                }
            }

            done += file.Size;
            lock (this._gate)
            {
                this._percent = (int)(done * 90 / total);
            }
        }

        if (downloadOnly)
        {
            return null; // the files are in place and checked; no backup, plan or manifest yet
        }

        string? backupZip = null;
        if (!skipBackup)
        {
            // The save game first (the database too): the copy restores it when the new version doesn't start.
            lock (this._gate)
            {
                this._message = "Backing up the save game";
                this._messageKey = "backingUp";
            }

            backupZip = await this.BackupAsync(http).ConfigureAwait(false);
        }

        // The new manifest: a signed one is kept byte for byte with its signature (never rebuilt from the parsed object, so
        // its buildMetadata, channel and signature stay intact); an unsigned offer is written from the hub's list as before.
        var updateFolder = Path.Combine(this._saveDir, "updates", next.Version);
        var newManifest = Path.Combine(updateFolder, "manifest.json");
        string? newSignature = null;
        Directory.CreateDirectory(updateFolder);
        if (signed is not null && signature is not null)
        {
            await File.WriteAllBytesAsync(newManifest, signed.Bytes, cancellationToken).ConfigureAwait(false);
            newSignature = Path.Combine(updateFolder, SignatureFileName);
            await File.WriteAllBytesAsync(newSignature, signature, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await File.WriteAllTextAsync(newManifest, JsonSerializer.Serialize(next), cancellationToken).ConfigureAwait(false);
        }

        var (extraPorts, extraAdminPorts) = UpdateApplier.ResolveExtraHostPorts(this._saveDir, this.CurrentAdminPort);
        var plan = new UpdatePlan(
            this._root,
            installed.Version,
            next.Version,
            staging,
            Path.Combine(updateFolder, "backup"),
            copies,
            removes,
            backupZip,
            this._webPort,
            this.CurrentAdminPort,
            newManifest,
            newSignature,
            extraPorts,
            extraAdminPorts,
            this._saveDir);
        UpdateApplier.Preflight(plan, this._trust);
        var planFile = Path.Combine(updateFolder, "plan.json");
        await File.WriteAllTextAsync(planFile, JsonSerializer.Serialize(plan, Json), cancellationToken).ConfigureAwait(false);
        return plan;
    }

    private async Task RunAsync(Func<Task> stopHnmo)
    {
        try
        {
            var offer = this.TakeOffer() ?? throw new InvalidOperationException("No authorized update from the hub.");
            var http = this._clients.CreateClient(DownloadClientName);
            http.Timeout = TimeSpan.FromMinutes(30);
            var plan = (await this.StagePlanAsync(http, offer, skipBackup: false, CancellationToken.None).ConfigureAwait(false))!;
            var planFile = Path.Combine(this._saveDir, "updates", plan.ToVersion, "plan.json");

            // The installer: a copy of this program, which isn't replaced while it runs.
            var runner = Path.Combine(this._saveDir, "updates", "runner");
            if (UpdateApplier.IsRunnerInUse(plan.Root))
            {
                throw new UserFacingUpdateException("The installer of the last update is still finishing: try again in a minute.", "installerStillFinishing");
            }

            if (this.IsBackupRestoreActive())
            {
                throw new UserFacingUpdateException("Cannot install an update while a backup restore is in progress. Nothing was changed. / Không thể cài đặt bản cập nhật khi đang khôi phục bản sao lưu.", "restoreInProgress");
            }

            HostSettingsStore.ThrowIfUnreadable(this.SettingsFile, HostSettingsStore.StartBusyWait);
            UpdateLeftovers.StartInstaller(() =>
            {
                if (StartInstallerForTests is null)
                {
                    if (Directory.Exists(runner))
                    {
                        Directory.Delete(runner, true);
                    }

                    CopyFolder(AppContext.BaseDirectory, runner);
                }

                lock (this._gate)
                {
                    this._state = "installing";
                    this._percent = 95;
                    this._message = "Installing: HNMO restarts in a moment";
                    this._messageKey = "installing";
                }

                if (StartInstallerForTests is { } startInstaller)
                {
                    startInstaller();
                }
                else
                {
                    StartRunner(PrepareRunnerHost(runner, plan.Root, Environment.ProcessPath), runner, ["--apply-update", planFile], Environment.ProcessId, this._saveDir)?.Dispose();
                }
            });
            this._logger.LogInformation("HNMO update {To}: installing; HNMO stops and starts again.", plan.ToVersion);
            await stopHnmo().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            this._logger.LogError(ex, "HNMO update failed before installing; nothing was changed.");
            UpdateApplier.AppendUpdateLog(this._saveDir, $"The update failed before installing; nothing was changed: {ex.Message}");
            var safeMessage = ex is UserFacingUpdateException
                ? ex.Message
                : ex is DownloadedFileException
                    ? WrongFileMessage
                    : "The update failed before installing; nothing was changed. See save/logs/update.log for details.";
            var safeKey = ex is UserFacingUpdateException ufe
                ? ufe.MessageKey
                : ex is DownloadedFileException
                    ? "wrongFile"
                    : "updateFailed";
            lock (this._gate)
            {
                this._state = "failed";
                this._message = safeMessage;
                this._messageKey = safeKey;
            }
        }
    }

    private async Task<string?> BackupAsync(HttpClient http)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{this._webPort}/api/control/backup");
            UpdaterHostToken.Add(request, this._saveDir);
            using var response = await http.SendAsync(request).ConfigureAwait(false);
            var text = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                this._logger.LogWarning("Pre-update backup failed with HTTP {StatusCode}: {Body}", (int)response.StatusCode, text);
                throw new UserFacingUpdateException("The save game couldn't be backed up. Nothing was changed. See save/logs/launcher.log, then try again.", "backupFailed");
            }

            // SF1: without a backup holding the database (pg_dump failed, or the database didn't answer) nothing is installed:
            // a way back couldn't bring the save game back.
            using var document = JsonDocument.Parse(text);
            var name = document.RootElement.TryGetProperty("backup", out var backup) && backup.TryGetProperty("fileName", out var n) ? n.GetString() : null;
            if (string.IsNullOrEmpty(name))
            {
                throw new UserFacingUpdateException("The update didn't start: the save game backup before it wasn't made (no backup file). Nothing was changed. See save/logs/launcher.log, then try again.", "backupNotCreated");
            }

            if (!document.RootElement.TryGetProperty("databaseDump", out var dump) || dump.ValueKind != JsonValueKind.True)
            {
                throw new UserFacingUpdateException($"The update didn't start: the backup before it ({name}) holds no copy of the database (the database didn't answer, or pg_dump failed). Nothing was changed. Start HNMO fully, then try again.", "backupMissingDb");
            }

            return name;
        }
        catch (HttpRequestException ex)
        {
            this._logger.LogWarning(ex, "Pre-update backup HTTP request failed.");
            throw new UserFacingUpdateException("The save game couldn't be backed up. Nothing was changed. See save/logs/launcher.log, then try again.", "backupFailed");
        }
    }

    private sealed class UserFacingUpdateException(string message, string? messageKey = null) : InvalidOperationException(message)
    {
        public string? MessageKey { get; } = messageKey;
    }

    /// <summary>A downloaded file isn't the one of the signed update.</summary>
    private sealed class DownloadedFileException(string message) : Exception(message);

    private bool IsBackupRestoreActive() =>
        GameLauncher.IsAnyRestoreInProgress || ControlOperations.IsRestoreInProgress || (this._isRestoreBlocked?.Invoke() ?? false);

    /// <summary>Whether a file exists with the size (when known) and SHA-256 of a manifest entry.</summary>
    /// <param name="path">The file.</param>
    /// <param name="file">The entry.</param>
    /// <returns><c>true</c> if it matches.</returns>
    internal static async Task<bool> IsExpectedFileAsync(string path, UpdateFile file)
    {
        if (!File.Exists(path) || (file.Size > 0 && new FileInfo(path).Length != file.Size))
        {
            return false;
        }

        return string.Equals(await HashAsync(path).ConfigureAwait(false), file.Sha256, StringComparison.OrdinalIgnoreCase);
    }

    internal static bool IsHubOrigin(string url)
    {
        var hub = DeveloperHubAddress.UpdateCheck;
        return Uri.TryCreate(url, UriKind.Absolute, out var downloadUri)
            && Uri.TryCreate(hub, UriKind.Absolute, out var hubUri)
            && string.Equals(downloadUri.GetLeftPart(UriPartial.Authority), hubUri.GetLeftPart(UriPartial.Authority), StringComparison.OrdinalIgnoreCase);
    }

    private static async Task DownloadAsync(HttpClient http, string url, string target, string sha256, long expectedSize, string? bearerToken, string machineId, CancellationToken cancellationToken)
    {
        var part = target + ".part";
        var origin = new Uri(url).GetLeftPart(UriPartial.Authority);
        var sendHubHeaders = IsHubOrigin(url);
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                if (sendHubHeaders && !string.IsNullOrWhiteSpace(bearerToken))
                {
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);
                }

                if (sendHubHeaders && !string.IsNullOrWhiteSpace(machineId))
                {
                    request.Headers.TryAddWithoutValidation("X-HNMO-Machine", machineId);
                }

                using (var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false))
                {
                    // The download client follows no redirect: a token is sent to the hub's own address only.
                    if ((int)response.StatusCode is >= 300 and < 400)
                    {
                        throw new UpdateRefusedException($"The update download was redirected to {response.Headers.Location?.GetLeftPart(UriPartial.Authority) ?? "another address"}; redirects are refused.");
                    }

                    if (response.RequestMessage?.RequestUri is { } final && final.GetLeftPart(UriPartial.Authority) != origin)
                    {
                        throw new UpdateRefusedException("The update download ended at another address; refused.");
                    }

                    response.EnsureSuccessStatusCode();
                    if (expectedSize >= 0 && response.Content.Headers.ContentLength is { } length && length != expectedSize)
                    {
                        throw new InvalidDataException($"A downloaded file has the wrong size ({length}, expected {expectedSize}).");
                    }

                    await using var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                    await using var destination = File.Create(part);
                    await source.CopyToAsync(destination, cancellationToken).ConfigureAwait(false);
                }

                if (expectedSize >= 0 && new FileInfo(part).Length != expectedSize)
                {
                    throw new InvalidDataException($"A downloaded file has the wrong size ({new FileInfo(part).Length}, expected {expectedSize}).");
                }

                if (!string.Equals(await HashAsync(part).ConfigureAwait(false), sha256, StringComparison.OrdinalIgnoreCase))
                {
                    throw new DownloadedFileException($"A downloaded file doesn't match its hash ({sha256}).");
                }

                File.Move(part, target, true);
                return;
            }
            catch (Exception ex) when (ex is not UpdateRefusedException && attempt < 3 && !cancellationToken.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromSeconds(2 * attempt), cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                File.Delete(part);
                throw;
            }
        }
    }

    /// <summary>The SHA-256 of a file, as lower-case hex.</summary>
    /// <param name="path">The file.</param>
    /// <returns>The hash.</returns>
    public static async Task<string> HashAsync(string path)
    {
        await using var stream = File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream).ConfigureAwait(false)).ToLowerInvariant();
    }

    internal static void CopyFolder(string from, string to)
    {
        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(from, file);
            if (relative.StartsWith("wwwroot", StringComparison.OrdinalIgnoreCase) || relative.StartsWith("vendor", StringComparison.OrdinalIgnoreCase))
            {
                continue; // the installer needs the program only, not the web game's pages
            }

            var target = Path.Combine(to, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, true);
        }
    }

    /// <summary>
    /// The program that starts the installer. A portable folder runs on the .NET runtime in its own runtime/&lt;rid&gt;
    /// folder, which the update may change or, on the move to this computer's own package, take away (I7). The installer
    /// would then lose the runtime it runs on halfway (seen in the local test: it stopped before it could check the new
    /// version or put the old one back). So a runtime inside the HNMO folder is copied next to the installer first and
    /// the installer runs on that copy; a self-contained program or a runtime outside the folder is used as it is.
    /// </summary>
    /// <param name="runner">The installer's folder (save/updates/runner).</param>
    /// <param name="root">The HNMO folder.</param>
    /// <param name="processPath">This process's program (Environment.ProcessPath).</param>
    /// <returns>The program to start the installer with.</returns>
    internal static string PrepareRunnerHost(string runner, string root, string? processPath)
    {
        var host = processPath ?? "dotnet";
        if (!Path.GetFileNameWithoutExtension(host).Equals("dotnet", StringComparison.OrdinalIgnoreCase) || !Path.IsPathRooted(host))
        {
            return host;
        }

        var dotnetRoot = Path.GetDirectoryName(Path.GetFullPath(host))!;
        var rootFull = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var compare = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!(dotnetRoot + Path.DirectorySeparatorChar).StartsWith(rootFull, compare))
        {
            return host;
        }

        var copy = Path.Combine(runner, "dotnet");
        CopyFolder(dotnetRoot, copy);
        return Path.Combine(copy, Path.GetFileName(host));
    }

    internal static Process? StartRunner(string host, string runner, IReadOnlyList<string> arguments, int processId, string? saveDirectory = null)
    {
        var isDotnetHost = Path.GetFileNameWithoutExtension(host).Equals("dotnet", StringComparison.OrdinalIgnoreCase);
        var start = isDotnetHost
            ? new ProcessStartInfo(host) { ArgumentList = { Path.Combine(runner, "HNMO.dll") } }
            : new ProcessStartInfo(Path.Combine(runner, Path.GetFileName(host)));
        RemoveRuntimeOverrides(start.Environment); // the installer's own runtime copy, not one named for HNMO
        GameLauncher.ApplyBundleExtractDirectory(start.Environment, saveDirectory, onlyIfUnset: true);
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        start.ArgumentList.Add("--wait-pid");
        start.ArgumentList.Add(processId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        start.WorkingDirectory = runner;
        start.UseShellExecute = false;
        start.CreateNoWindow = true;
        return Process.Start(start);
    }

    /// <summary>Takes away the variables that would point the installer at another .NET runtime than its own copy.</summary>
    /// <param name="environment">The installer's environment.</param>
    internal static void RemoveRuntimeOverrides(IDictionary<string, string?> environment)
    {
        foreach (var name in new[] { "DOTNET_ROOT", "DOTNET_ROOT_X64", "DOTNET_ROOT_ARM64", "DOTNET_ROOT_X86", "DOTNET_ROOT(x86)" })
        {
            environment.Remove(name);
        }
    }

    /// <summary>
    /// Formats the result text and localization key for a completed update, reporting when Season 6.3 data is still being moved.
    /// </summary>
    /// <param name="version">The installed HNMO version.</param>
    /// <param name="moveState">The Season 6.3 move state, if present.</param>
    /// <returns>The English fallback message and its localization key.</returns>
    internal static (string Message, string MessageKey) FormatDoneResult(string? version, WorldDataMoveState? moveState)
    {
        var label = string.IsNullOrWhiteSpace(version) ? "HNMO" : $"HNMO {version}";
        if (moveState is { State: WorldDataMoveState.Pending })
        {
            return ($"Updated to {label}. The Season 6.3 data is still being moved into its own database.", UpdatedMovingWorldDataMessageKey);
        }

        if (moveState is { State: WorldDataMoveState.Failed, IsMovedBack: false }
            && !string.IsNullOrWhiteSpace(version)
            && string.Equals(moveState.Version, version, StringComparison.Ordinal))
        {
            return ($"Updated to {label}. The Season 6.3 data wasn't moved into its own database; see the Seasons page.", UpdatedMoveFailedMessageKey);
        }

        return ($"Updated to {label}.", UpdatedMessageKey);
    }

    internal static (string? Message, string? MessageKey) ResolveDoneResultForStatus(
        string version,
        string? lastMessage,
        string? lastMessageKey,
        WorldDataMoveState? moveState)
    {
        if (moveState is { State: WorldDataMoveState.Pending })
        {
            return FormatDoneResult(version, moveState);
        }

        if (moveState is null)
        {
            return (lastMessage, lastMessageKey);
        }

        if (string.Equals(lastMessageKey, UpdatedMovingWorldDataMessageKey, StringComparison.Ordinal)
            || string.Equals(lastMessageKey, UpdatedMoveFailedMessageKey, StringComparison.Ordinal))
        {
            if (moveState is { State: WorldDataMoveState.Failed, IsMovedBack: false } && moveState.Version is null)
            {
                return FormatDoneResult(version, moveState with { Version = version });
            }

            return FormatDoneResult(version, moveState);
        }

        if (moveState is { State: WorldDataMoveState.Failed, IsMovedBack: false }
            && string.Equals(moveState.Version, version, StringComparison.Ordinal))
        {
            return FormatDoneResult(version, moveState);
        }

        if (moveState is { State: WorldDataMoveState.Done }
            && string.Equals(moveState.Version, version, StringComparison.Ordinal)
            && lastMessageKey is null)
        {
            return FormatDoneResult(version, moveState);
        }

        return (lastMessage, lastMessageKey);
    }

    private void ReadLastResult()
    {
        try
        {
            var file = Path.Combine(this._saveDir, "updates", "last.json");
            if (!File.Exists(file))
            {
                return;
            }

            var info = new FileInfo(file);
            var seen = (info.LastWriteTimeUtc, info.Length);
            if (seen == this._lastResultSeen)
            {
                return; // read already; a state set here since then (a failed check) stays
            }

            using var document = JsonDocument.Parse(File.ReadAllText(file));
            var root = document.RootElement;
            var newState = root.TryGetProperty("state", out var state) ? state.GetString() ?? "idle" : "idle";
            var newMessage = root.TryGetProperty("message", out var message) ? message.GetString() : null;
            var newMessageKey = root.TryGetProperty("messageKey", out var mk) ? mk.GetString() : null;
            if (string.IsNullOrWhiteSpace(newMessageKey) && string.Equals(newState, "rolled-back", StringComparison.Ordinal))
            {
                newMessageKey = "rolledBack";
            }

            this._state = newState;
            this._message = newMessage;
            this._messageKey = newMessageKey;
            this._lastResultSeen = seen; // only once read whole: a half-written file is read again next time
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            // no last result
        }
    }
}

/// <summary>The installer: run from a copy of the launcher with --apply-update while HNMO is stopped.</summary>
internal static class UpdateApplier
{
    // How long the new version may take to start (the first start of a big save game can take a few minutes);
    // HNMO_UPDATE_START_MINUTES changes it (tests).
    internal static TimeSpan StartTimeout { get; set; } =
        int.TryParse(Environment.GetEnvironmentVariable("HNMO_UPDATE_START_SECONDS"), out var seconds) && seconds > 0
            ? TimeSpan.FromSeconds(seconds)
            : TimeSpan.FromMinutes(int.TryParse(Environment.GetEnvironmentVariable("HNMO_UPDATE_START_MINUTES"), out var minutes) && minutes > 0 ? minutes : 10);

    /// <summary>Gets or sets what starts HNMO instead of its start script (tests: a stand-in that answers on the ports).</summary>
    internal static Action<string>? StartHnmoForTests { get; set; }

    /// <summary>Installs the planned update, starts HNMO and goes back to the old version if it doesn't start.</summary>
    /// <param name="planFile">The plan.</param>
    /// <param name="waitForProcess">The launcher's process, which ends first.</param>
    /// <returns>The exit code.</returns>
    public static async Task<int> RunAsync(string planFile, int waitForProcess)
    {
        var plan = JsonSerializer.Deserialize<UpdatePlan>(await File.ReadAllTextAsync(planFile).ConfigureAwait(false))
            ?? throw new InvalidDataException("The update plan can't be read.");
        var saveDir = plan.SaveDir ?? HnmoUpdater.ResolveDataDir(plan.Root);
        var log = Path.Combine(saveDir, "logs", "update.log");
        Directory.CreateDirectory(Path.GetDirectoryName(log)!);
        void Log(string text)
        {
            MarkProgress(); // each step is progress (SF3)
            File.AppendAllText(log, $"{ControlOperations.FormatSydneyTime(DateTimeOffset.UtcNow)} {text}{Environment.NewLine}");
        }

        var (extraTcpPorts, extraAdminPorts) = ResolveExtraHostPorts(saveDir, plan.AdminPort, plan);
        var allPorts = new[] { plan.WebPort, plan.AdminPort }.Concat(extraAdminPorts).Concat(extraTcpPorts).Where(p => p > 0).Distinct().ToArray();

        Log($"Update {plan.FromVersion} → {plan.ToVersion}: waiting for HNMO to stop.");
        await WaitForExitAsync(waitForProcess).ConfigureAwait(false);
        await WaitForPortsFreeAsync(allPorts).ConfigureAwait(false);

        // Until the new version is seen running, the journal stays and a marker says so: if this installer stops (killed,
        // power cut) before it confirms the new version, the next start puts the old version back (SF1). That this
        // installer runs is told by the lock it holds on save/updates/runner/.in-use (Program.cs), not by the marker.
        var updateFolder = Path.GetDirectoryName(plan.BackupFolder)!;
        var settingsPath = Path.Combine(saveDir, HostSettingsStore.FileName);
        try
        {
            HostSettingsStore.ThrowIfUnreadable(settingsPath, HostSettingsStore.StartBusyWait);
        }
        catch (HostSettingsUnreadableException ex)
        {
            Log($"Not installed: {ex.Message}");
            WriteResult(saveDir, "failed", $"The update to {plan.ToVersion} wasn't installed. {HostSettingsUnreadableException.En}");
            await WaitForTrayToEndAsync(plan.Root).ConfigureAwait(false);
            StartHnmo(plan.Root);
            return 1;
        }

        var marker = VerifyMarker.For(plan, started: false);
        WriteVerifyMarker(updateFolder, marker);
        List<(string Target, string? Backup)> moved;
        try
        {
            moved = ApplyFiles(plan, UpdateTrust.Embedded, Log, keepJournal: true);
            Log($"Installed {plan.Copies.Count} files, took away {plan.Removes.Count}. Starting HNMO {plan.ToVersion}.");
        }
        catch (Exception ex)
        {
            Log($"Installing failed ({ex.Message}): the old files are back.");
            WriteResult(saveDir, "failed", $"The update to {plan.ToVersion} couldn't be installed ({ex.Message}); HNMO {plan.FromVersion} runs as before.");
            DeleteVerifyState(updateFolder);
            await WaitForTrayToEndAsync(plan.Root).ConfigureAwait(false);
            StartHnmo(plan.Root);
            return 1;
        }

        marker = marker with { Started = true, StartedUtcTicks = DateTime.UtcNow.Ticks };
        WriteVerifyMarker(updateFolder, marker);
        await WaitForTrayToEndAsync(plan.Root).ConfigureAwait(false);
        StartHnmo(plan.Root);
        if (await WaitForHnmoAsync(plan.WebPort, plan.AdminPort, extraAdminPorts, extraTcpPorts, Log).ConfigureAwait(false))
        {
            var (pruned, oldBackups) = Confirm(plan);
            Log($"HNMO {plan.ToVersion} runs.{(pruned > 0 ? $" {pruned} emptied folder(s) taken away." : string.Empty)}{(oldBackups > 0 ? $" {oldBackups} older backup(s) taken away." : string.Empty)}");
            WriteDoneResult(saveDir, plan.ToVersion);
            return 0;
        }

        // A file which another program only holds for a moment is no reason to keep a version which doesn't start.
        if (HostSettingsStore.IsUnreadable(settingsPath, HostSettingsStore.StartBusyWait))
        {
            // The old version couldn't read the file either, and one before 1.0.8 would write default settings over it. The
            // new version stays, and starts once the file is good again.
            Confirm(plan);
            Log($"HNMO {plan.ToVersion} is installed but doesn't start: {HostSettingsUnreadableException.Both}");
            WriteResult(saveDir, "failed", $"HNMO {plan.ToVersion} is installed. {HostSettingsUnreadableException.En}");
            return 2;
        }

        // The new version didn't start: the old files, the old version, then the save game from before. The marker and
        // the journal go last (M1): stopped on the way, the next start finishes the way back.
        Log($"HNMO {plan.ToVersion} didn't start within {StartTimeout.TotalMinutes} minutes: going back to {plan.FromVersion}.");
        await StopHnmoAsync(plan.WebPort, saveDir, allPorts).ConfigureAwait(false);
        await WaitForTrayToEndAsync(plan.Root).ConfigureAwait(false);
        PutBack(moved);
        marker = marker with { FilesBack = true };
        WriteVerifyMarker(updateFolder, marker);
        StartHnmo(plan.Root);
        if (!await RestoreSaveBeforeGameAsync(plan, updateFolder, marker, saveDir, Log).ConfigureAwait(false))
        {
            // The marker stays (files back, save not): the game server stays held and the next start tries again.
            WriteResult(saveDir, "failed", $"HNMO {plan.ToVersion} didn't start and HNMO {plan.FromVersion} is back, but the save game from before the update couldn't be restored by itself: restore it {RescueText.RestoreEn()}. See save/logs/update.log.");
            return 2;
        }

        WriteResult(saveDir, "rolled-back", $"HNMO {plan.ToVersion} didn't start, so HNMO {plan.FromVersion} and the save game from before the update are back. See save/logs/update.log.");
        DeleteVerifyState(updateFolder);
        return 2;
    }

    /// <summary>
    /// The new version runs: the marker says so, then the journal and the marker go (from now on nothing rolls this update back), then the folders
    /// the update emptied (a portable folder that became per-OS: runtime/&lt;other system&gt;/...) and the backups of
    /// older updates; the backup of this one stays, the one rollback set kept (SF5).
    /// </summary>
    /// <param name="plan">The plan.</param>
    /// <returns>The folders and the older backups taken away.</returns>
    internal static (int Pruned, int OldBackups) Confirm(UpdatePlan plan)
    {
        // First, in one step, the marker says "confirmed": whatever stops below, nothing undoes this update any more (S2).
        var updateFolder = Path.GetDirectoryName(plan.BackupFolder)!;
        WriteVerifyMarker(updateFolder, (ReadVerifyMarker(updateFolder) ?? VerifyMarker.For(plan, started: true)) with { Confirmed = true });
        FinishConfirmed(updateFolder);
        var pruned = PruneEmptyFolders(plan.Root, plan.Removes);
        var oldBackups = RemoveOlderBackups(plan.SaveDir ?? HnmoUpdater.ResolveDataDir(plan.Root), Path.GetFileName(updateFolder));
        return (pruned, oldBackups);
    }

    /// <summary>Takes away the backups (save/updates/&lt;version&gt;/backup) of every update but <paramref name="keepVersion"/>.</summary>
    /// <param name="saveDir">The save folder.</param>
    /// <param name="keepVersion">The update whose backup stays.</param>
    /// <returns>How many were taken away.</returns>
    internal static int RemoveOlderBackups(string saveDir, string keepVersion)
    {
        var updates = Path.Combine(saveDir, "updates");
        if (!Directory.Exists(updates))
        {
            return 0;
        }

        var count = 0;
        foreach (var folder in Directory.EnumerateDirectories(updates))
        {
            var name = Path.GetFileName(folder);
            var backup = Path.Combine(folder, "backup");
            if (name == keepVersion || name == RunnerFolderName || !Directory.Exists(backup)
                || File.Exists(Path.Combine(folder, JournalFileName)) || File.Exists(Path.Combine(folder, VerifyFileName)))
            {
                continue; // the kept set, the installer, or an update still in flight
            }

            try
            {
                Directory.Delete(backup, true);
                count++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // tried again after the next update
            }
        }

        return count;
    }

    /// <summary>What a start finds of an update not confirmed running (SF1), and what it does about it.</summary>
    internal enum PendingKind
    {
        /// <summary>Nothing to do: HNMO starts.</summary>
        None,

        /// <summary>Installed, never confirmed running, and no installer runs: start one that puts the old version back.</summary>
        RollBack,

        /// <summary>An installer is putting the old version back right now and starts it when done: this start ends.</summary>
        RollingBack,

        /// <summary>An installer is swapping the files of an update right now and starts HNMO when done: this start ends (N6).</summary>
        Installing,

        /// <summary>Going back failed too often, or its state can't be read: no more tries by itself (M2); this start fails with a message.</summary>
        GaveUp,

        /// <summary>The new version of an unconfirmed update still runs (its process, or its web port) but doesn't answer: this start ends; nothing goes back under it (S1).</summary>
        NewVersionRunning,

        /// <summary>The old files are back but the save game from before the update isn't (two tries failed): HNMO starts with its game server held until the host restores it (S-D).</summary>
        RestoreNeeded,
    }

    /// <summary>How many installers may try to put the old version back before HNMO stops trying by itself (M2).</summary>
    internal const int MaxRollBackAttempts = 2;

    /// <summary>
    /// Gets how long an installer may make no progress before its lock counts as one that can't be checked (S2, SF3). The
    /// installer writes the time into <see cref="RunnerLockSinceFileName"/> at each step and in each wait (every few seconds),
    /// so this is "nothing moved for half an hour", not the length of its whole run (its waits add up to about 49 minutes).
    /// </summary>
    internal static TimeSpan StuckInstallerAfter => TimeSpan.FromMinutes(30);

    /// <summary>A progress time this far in the future (the clock went back) counts as stale too.</summary>
    internal static readonly TimeSpan FutureProgressTolerance = TimeSpan.FromMinutes(2);

    private static string? s_progressFile;

    /// <summary>The exit code of a start that found a way back that failed too often (the tray and start-hnmo.sh show their own message for it).</summary>
    internal const int RollBackStoppedExitCode = 75;

    /// <summary>
    /// Looks for an update in the HNMO folder that was installed but never confirmed running, whose installer is gone (killed,
    /// or the computer restarted while it waited for the new version): its journal and its marker are still there (SF1). While
    /// an installer runs (it holds save/updates/runner/.in-use) the installer decides: the new version it started never rolls
    /// itself back. A confirmed marker only finishes its clean-up: nothing of a confirmed update is undone (S2).
    /// </summary>
    /// <param name="root">The HNMO folder.</param>
    /// <returns>What to do, the update's folder (save/updates/&lt;version&gt;) and its marker (<c>null</c> when it can't be read).</returns>
    internal static (PendingKind Kind, string? Folder, VerifyMarker? Marker) CheckPending(string root)
    {
        var updates = Path.Combine(HnmoUpdater.ResolveDataDir(root), "updates");
        if (!Directory.Exists(updates))
        {
            return (PendingKind.None, null, null);
        }

        var installerRuns = IsRunnerInUse(root);
        foreach (var folder in Directory.EnumerateDirectories(updates))
        {
            var (state, marker) = ReadVerifyMarkerState(folder);
            if (state == MarkerState.Missing)
            {
                continue;
            }

            var hasJournal = File.Exists(Path.Combine(folder, JournalFileName));
            if (state == MarkerState.Newer)
            {
                return installerRuns ? UnderInstaller(root, folder, PendingKind.Installing, null) : (PendingKind.GaveUp, folder, null);
            }

            if (state == MarkerState.Unreadable)
            {
                // S-A: never a silent start over a journal whose marker can't be read.
                if (installerRuns)
                {
                    return UnderInstaller(root, folder, PendingKind.Installing, null);
                }

                if (!hasJournal)
                {
                    TryDelete(Path.Combine(folder, VerifyFileName)); // nothing left to undo
                    continue;
                }

                if (RebuildMarker(folder) is { } rebuilt)
                {
                    marker = rebuilt;
                }
                else
                {
                    return (PendingKind.GaveUp, folder, null);
                }
            }

            if (marker!.Confirmed)
            {
                FinishConfirmed(folder);
                continue;
            }

            if (installerRuns)
            {
                if (!marker.Started && marker.RollBackAttempts == 0)
                {
                    return UnderInstaller(root, folder, PendingKind.Installing, marker); // N6: the files are being swapped
                }

                if (marker.RollBackAttempts > 0 && !marker.FilesBack)
                {
                    // Its way back hasn't put the old files back yet: this start ends (the installer starts HNMO when done).
                    return UnderInstaller(root, folder, PendingKind.RollingBack, marker);
                }

                // The version the installer started (old or new) runs; the installer decides (S2: unless its lock looks stuck).
                return UnderInstaller(root, folder, PendingKind.None, marker) is { Kind: PendingKind.GaveUp } stuck ? stuck : (PendingKind.None, null, null);
            }

            if (!hasJournal)
            {
                TryDelete(Path.Combine(folder, VerifyFileName)); // nothing left to undo
                continue;
            }

            // S-E: the new version answered once (its heartbeat is written only after a healthy check): it stays.
            if (marker.Started && !marker.FilesBack && HasHealthyHeartbeat(folder, marker) && HnmoUpdater.ReadVersion(root) == marker.ToVersion
                && TryConfirm(root, folder, $"HNMO {marker.ToVersion} had answered on both of its ports (its heartbeat) before it stopped: the update is confirmed, nothing goes back."))
            {
                continue;
            }

            // S1: never go back under a version that still runs. One that answers now is confirmed; one that doesn't yet ends this start.
            if (IsHnmoRunning(root, folder, out var plan))
            {
                if (marker.Started && !marker.FilesBack && plan is not null && HnmoUpdater.ReadVersion(root) == marker.ToVersion)
                {
                    var (extraTcpPorts, extraAdminPorts) = ResolveExtraHostPorts(HnmoUpdater.ResolveDataDir(root), plan.AdminPort, plan);
                    var (healthy, warnings) = CheckHealthAsync(plan.WebPort, plan.AdminPort, extraAdminPorts, extraTcpPorts).GetAwaiter().GetResult();
                    if (healthy)
                    {
                        var saveDir = HnmoUpdater.ResolveDataDir(root);
                        foreach (var warning in warnings)
                        {
                            AppendUpdateLog(saveDir, warning);
                        }

                        if (TryConfirm(root, folder, $"HNMO {marker.ToVersion} was found running and answering: the update is confirmed, nothing goes back."))
                        {
                            continue;
                        }
                    }
                }

                return (PendingKind.NewVersionRunning, folder, marker);
            }

            if (marker.RollBackAttempts >= MaxRollBackAttempts)
            {
                // S-D: the old files are back already; only the save game step failed. HNMO starts, its game server held
                // until the host restores the save game from before the update (old programs never run on the new database).
                return marker.FilesBack ? (PendingKind.RestoreNeeded, folder, marker) : (PendingKind.GaveUp, folder, marker);
            }

            return (PendingKind.RollBack, folder, marker);
        }

        return (PendingKind.None, null, null);
    }

    /// <summary>The update folder to undo (<see cref="CheckPending"/>), or <c>null</c>.</summary>
    /// <param name="root">The HNMO folder.</param>
    /// <returns>The folder.</returns>
    internal static string? FindUnconfirmed(string root) => CheckPending(root) is (PendingKind.RollBack, { } folder, _) ? folder : null;

    /// <summary>
    /// Starts an installer (a copy of this program, as for an update) that waits for this process to end and then puts back
    /// the version from before the unconfirmed update in <paramref name="updateFolder"/>; this program can't replace its own
    /// files while it runs. Counts the try in the marker first (M2). The caller holds the start lock (<see cref="HoldStartLock"/>)
    /// and ends right after.
    /// </summary>
    /// <param name="root">The HNMO folder.</param>
    /// <param name="updateFolder">The update to undo.</param>
    /// <returns><c>true</c> when the installer started (it holds its lock, or still starts).</returns>
    internal static bool TryStartRollBack(string root, string updateFolder)
    {
        try
        {
            var marker = ReadVerifyMarker(updateFolder) ?? throw new InvalidDataException("The update's marker can't be read.");
            WriteVerifyMarker(updateFolder, marker with { RollBackAttempts = marker.RollBackAttempts + 1 });
            var runner = Path.Combine(HnmoUpdater.ResolveDataDir(root), "updates", RunnerFolderName);
            if (Directory.Exists(runner))
            {
                Directory.Delete(runner, true);
            }

            HnmoUpdater.CopyFolder(AppContext.BaseDirectory, runner);
            var host = HnmoUpdater.PrepareRunnerHost(runner, root, Environment.ProcessPath);
            using var started = HnmoUpdater.StartRunner(host, runner, ["--roll-back", updateFolder], Environment.ProcessId, HnmoUpdater.ResolveDataDir(root));

            // Until it holds its lock, another start would not see it: this start holds the start lock that long. A slow
            // start (a cold disk, a virus scan) is waited for while the installer lives (N2); only one that ended failed.
            var until = DateTime.UtcNow.AddMinutes(3);
            while (!IsRunnerInUse(root) && DateTime.UtcNow < until)
            {
                if (started is null || started.HasExited)
                {
                    return IsRunnerInUse(root);
                }

                Thread.Sleep(200);
            }

            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException or InvalidDataException or JsonException)
        {
            return false;
        }
    }

    /// <summary>
    /// The installer started by <see cref="TryStartRollBack"/>: puts the old version back, starts it and restores the save
    /// game from before the update before the old game server runs (<see cref="IsSaveRestorePending"/>: old programs never
    /// run on the new version's database). Each step done is written to the marker, which goes last (M1): stopped on the
    /// way, the next start goes on from there. Any failure is logged and written as the update's result (M2).
    /// </summary>
    /// <param name="updateFolder">The unconfirmed update (save/updates/&lt;version&gt;).</param>
    /// <param name="waitForProcess">The launcher that started this, which ends first.</param>
    /// <returns>The exit code.</returns>
    internal static async Task<int> RollBackUnconfirmedAsync(string updateFolder, int waitForProcess)
    {
        var root = Path.GetFullPath(Path.Combine(updateFolder, "..", "..", ".."));
        var saveDir = HnmoUpdater.ResolveDataDir(root);
        void Log(string text)
        {
            MarkProgress(); // each step is progress (SF3)
            AppendUpdateLog(saveDir, text);
        }

        var attempt = 0;
        try
        {
            var plan = JsonSerializer.Deserialize<UpdatePlan>(await File.ReadAllTextAsync(Path.Combine(updateFolder, "plan.json")).ConfigureAwait(false))
                ?? throw new InvalidDataException("The update plan can't be read.");
            var marker = ReadVerifyMarker(updateFolder) ?? throw new InvalidDataException("The update's marker can't be read.");
            attempt = marker.RollBackAttempts;
            var (extraTcpPorts, extraAdminPorts) = ResolveExtraHostPorts(saveDir, plan.AdminPort, plan);
            var allPorts = new[] { plan.WebPort, plan.AdminPort }.Concat(extraAdminPorts).Concat(extraTcpPorts).Where(p => p > 0).Distinct().ToArray();
            await WaitForExitAsync(waitForProcess).ConfigureAwait(false);
            await WaitForTrayToEndAsync(root).ConfigureAwait(false);
            await WaitForPortsFreeAsync(allPorts).ConfigureAwait(false);
            if (!marker.FilesBack)
            {
                var count = RollBackFiles(root, updateFolder);
                marker = marker with { FilesBack = true };
                WriteVerifyMarker(updateFolder, marker);
                Log($"The update {plan.FromVersion} → {plan.ToVersion} was never confirmed running (its installer stopped): {count} file(s) put back, starting HNMO {plan.FromVersion}.");
            }
            else
            {
                Log($"The update {plan.FromVersion} → {plan.ToVersion}: its files were put back before; starting HNMO {plan.FromVersion}.");
            }

            StartHnmo(root);
            if (!await RestoreSaveBeforeGameAsync(plan, updateFolder, marker, saveDir, Log).ConfigureAwait(false))
            {
                // The marker stays (files back, save not): the game server stays held, the next start tries again (S-D after two).
                throw new IOException("the save game from before the update couldn't be restored by itself");
            }

            WriteResult(saveDir, "rolled-back", $"The update to HNMO {plan.ToVersion} was never confirmed running, so HNMO {plan.FromVersion} and the save game from before the update are back. See save/logs/update.log.");
            DeleteVerifyState(updateFolder);
            return 0;
        }
        catch (Exception ex)
        {
            Log($"Going back from an unconfirmed update failed (try {attempt} of {MaxRollBackAttempts}): {ex.GetType().Name}: {ex.Message}");
            try
            {
                WriteResult(saveDir, "failed", $"HNMO couldn't go back from an update never confirmed running ({ex.Message}). See save/logs/update.log.");
            }
            catch (Exception writeFailed) when (writeFailed is IOException or UnauthorizedAccessException)
            {
                // logged above
            }

            return 1;
        }
    }

    /// <summary>
    /// An installer that couldn't take its lock (another one holds it): nothing is installed; HNMO, which stopped for the
    /// update, starts again as it was (S-C).
    /// </summary>
    /// <param name="planFile">The update's plan.</param>
    /// <param name="waitForProcess">The launcher that started this, which ends first.</param>
    /// <returns>The exit code.</returns>
    internal static async Task<int> AbandonUpdateAsync(string planFile, int waitForProcess)
    {
        var plan = JsonSerializer.Deserialize<UpdatePlan>(await File.ReadAllTextAsync(planFile).ConfigureAwait(false))
            ?? throw new InvalidDataException("The update plan can't be read.");
        var saveDir = plan.SaveDir ?? HnmoUpdater.ResolveDataDir(plan.Root);
        AppendUpdateLog(saveDir, $"Update {plan.FromVersion} → {plan.ToVersion}: another installer holds save/updates/runner/{RunnerLockFileName}, so nothing was installed; HNMO {plan.FromVersion} starts again.");
        var (extraTcpPorts, extraAdminPorts) = ResolveExtraHostPorts(saveDir, plan.AdminPort, plan);
        var allPorts = new[] { plan.WebPort, plan.AdminPort }.Concat(extraAdminPorts).Concat(extraTcpPorts).Where(p => p > 0).Distinct().ToArray();
        await WaitForExitAsync(waitForProcess).ConfigureAwait(false);
        await WaitForPortsFreeAsync(allPorts).ConfigureAwait(false);
        await WaitForTrayToEndAsync(plan.Root).ConfigureAwait(false);
        StartHnmo(plan.Root);
        WriteResult(saveDir, "failed", $"The update to {plan.ToVersion} wasn't installed: another installer was running. HNMO {plan.FromVersion} runs as before; try again in a minute.");
        return 1;
    }

    /// <summary>
    /// For the running launcher (S-E): an update whose installer stopped while it waited for this version to answer leaves
    /// a marker "started, not confirmed". Each time this version answers on both of its ports it writes a heartbeat (so a
    /// later start knows it ran healthy, <see cref="HasHealthyHeartbeat"/>); once no installer runs either, it confirms the
    /// update itself, holding the start lock, so a later start never goes back from a good update.
    /// </summary>
    /// <param name="root">The HNMO folder.</param>
    /// <param name="webPort">This launcher's web port.</param>
    /// <param name="adminPort">The admin panel's port.</param>
    /// <param name="cancellationToken">Ends with the launcher.</param>
    /// <returns>The folder confirmed, or <c>null</c>.</returns>
    internal static Task<string?> ConfirmWhenHealthyAsync(string root, int webPort, int adminPort, CancellationToken cancellationToken)
        => ConfirmWhenHealthyAsync(root, webPort, () => adminPort, cancellationToken);

    /// <inheritdoc cref="ConfirmWhenHealthyAsync(string, int, int, CancellationToken)"/>
    /// <remarks>
    /// The admin port is asked each time: only during the first start after an update from 1.0.7 HNMO learns which seasons
    /// have old characters, and so which one runs. The installer (the one of the old version) still waits for the port in
    /// its plan; see <see cref="InstallerAdminPort"/>.
    /// </remarks>
    internal static async Task<string?> ConfirmWhenHealthyAsync(
        string root,
        int webPort,
        Func<int> resolveAdminPort,
        CancellationToken cancellationToken,
        Func<IReadOnlyList<int>>? resolveAllAdminPorts = null)
    {
        await using var installerPort = new InstallerAdminPort();
        string? lastProblem = null;
        var delay = TimeSpan.FromSeconds(5);
        while (!cancellationToken.IsCancellationRequested)
        {
            var folder = FindStartedByInstaller(root);
            if (folder is null)
            {
                return null;
            }

            var saveDir = HnmoUpdater.ResolveDataDir(root);
            var adminPort = resolveAdminPort();
            var (extraTcpPorts, extraAdminPorts) = ResolveExtraHostPorts(saveDir, adminPort);
            var (healthy, warnings) = await CheckHealthAsync(webPort, adminPort, extraAdminPorts, extraTcpPorts).ConfigureAwait(false);
            string? portProblem;
            try
            {
                // Its answer there means "the update is good": only when every season which should run answers.
                var answer = healthy && IsRunnerInUse(root) && await DoAllAnswerAsync(resolveAllAdminPorts?.Invoke() ?? []).ConfigureAwait(false);
                portProblem = await installerPort.UpdateAsync(answer ? ReadPlannedAdminPort(folder) : 0, adminPort).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // Never ends this loop: without it nothing confirms the update.
                portProblem = $"Answering the installer failed ({ex.GetType().Name}: {ex.Message}); tried again.";
            }

            if (portProblem is not null && portProblem != lastProblem)
            {
                AppendUpdateLog(saveDir, portProblem);
                lastProblem = portProblem;
            }

            if (healthy)
            {
                using var startLock = HoldStartLock(root, TimeSpan.FromSeconds(2)); // N-a: not while a start looks
                if (startLock is not null && FindStartedByInstaller(root) == folder)
                {
                    WriteHeartbeat(folder, ReadVerifyMarker(folder)?.StartedUtcTicks ?? 0); // only after a healthy check (M1)
                    if (!IsRunnerInUse(root))
                    {
                        foreach (var warning in warnings)
                        {
                            AppendUpdateLog(saveDir, warning);
                        }

                        if (TryConfirm(root, folder, $"HNMO {HnmoUpdater.ReadVersion(root)} runs and its installer stopped before it said so: this HNMO confirmed the update itself."))
                        {
                            return folder; // N-c: nothing more is written for it
                        }
                    }
                }
            }

            try
            {
                await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return null;
            }

            delay = TimeSpan.FromSeconds(installerPort.IsOpen ? 2 : 15);
        }

        return null;
    }

    /// <summary>Confirms the update in <paramref name="updateFolder"/>, logs why and writes the result; a failure is logged and leaves it as it was (N-b).</summary>
    private static bool TryConfirm(string root, string updateFolder, string why)
    {
        var saveDir = HnmoUpdater.ResolveDataDir(root);
        try
        {
            var version = HnmoUpdater.ReadVersion(root) ?? ReadPlan(updateFolder)?.ToVersion;
            ConfirmFolder(updateFolder);
            AppendUpdateLog(saveDir, why);
            WriteDoneResult(saveDir, version);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            AppendUpdateLog(saveDir, $"Confirming the update in {Path.GetFileName(updateFolder)} failed ({ex.GetType().Name}: {ex.Message}); tried again later.");
            return false;
        }
    }

    /// <summary>The update whose new version (the installed one, version.json) was started and never confirmed, nor walked back.</summary>
    /// <param name="root">The HNMO folder.</param>
    /// <returns>Its folder, or <c>null</c>.</returns>
    internal static string? FindStartedByInstaller(string root)
    {
        var updates = Path.Combine(HnmoUpdater.ResolveDataDir(root), "updates");
        var installed = HnmoUpdater.ReadVersion(root);
        if (!Directory.Exists(updates) || installed is null)
        {
            return null;
        }

        return Directory.EnumerateDirectories(updates).FirstOrDefault(folder =>
            ReadVerifyMarker(folder) is { Confirmed: false, Started: true, FilesBack: false, RollBackAttempts: 0 } marker
            && marker.ToVersion == installed
            && File.Exists(Path.Combine(folder, JournalFileName)));
    }

    private static int ReadPlannedAdminPort(string updateFolder) => ReadPlan(updateFolder)?.AdminPort ?? 0;

    private static async Task<bool> DoAllAnswerAsync(IReadOnlyList<int> adminPorts)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        foreach (var port in adminPorts)
        {
            try
            {
                using var answer = await http.GetAsync($"http://127.0.0.1:{port}/").ConfigureAwait(false);
                if ((int)answer.StatusCode >= 500)
                {
                    return false;
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                return false;
            }
        }

        return true;
    }

    private static void ConfirmFolder(string updateFolder)
    {
        var plan = JsonSerializer.Deserialize<UpdatePlan>(File.ReadAllText(Path.Combine(updateFolder, "plan.json")))
            ?? throw new InvalidDataException("The update plan can't be read.");
        Confirm(plan);
    }

    internal sealed record RealmPortBinding(string Season, int AdminPort, int GamePortOffset, bool SplitDatabase);

    internal const string SharedHostRealmId = "shared";

    internal sealed record HostPortTopology(
        bool StandaloneSharedHostMode,
        bool SplitSeasonSixDatabase,
        int PrimaryAdminPort,
        int PrimaryConnectServerPort,
        int DatabasePort,
        IReadOnlyList<RealmPortBinding> Realms,
        int[] ExtraTcpPorts,
        int[] ExtraAdminPorts)
    {
        public bool IsZeroSeasonSharedHost => this.StandaloneSharedHostMode && this.Realms.Count == 0;
    }

    internal sealed record FullSplitHealthReport(
        bool SharedHostHealthy,
        IReadOnlyList<(string Season, int AdminPort, bool Healthy, string? Warning)> RealmResults,
        IReadOnlyList<string> Warnings)
    {
        public bool AllRealmsHealthy => this.RealmResults.All(r => r.Healthy);
    }

    internal sealed record OrderedLifecycleResult(
        bool Ok,
        IReadOnlyList<string> Steps,
        string? Error = null);

    internal static HostPortTopology ResolveHostPortTopology(
        HostSettings settings,
        int fallbackAdminPort = 8095,
        bool? standaloneSharedHostOverride = null,
        bool? splitSeasonSixOverride = null,
        bool seasonNineDataAvailable = true,
        string? primarySeason = null)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var sharedMode = standaloneSharedHostOverride ?? HnmoSeasonInstance.IsStandaloneSharedHostEnabled(settings);
        var splitS6 = splitSeasonSixOverride ?? (sharedMode || HnmoSeasonInstance.IsSplitSeasonSixEnabled());
        var s6On = settings.SeasonSixEnabled;
        var s9On = settings.SeasonNineEnabled && seasonNineDataAvailable;
        var classicOn = settings.ClassicEnabled || settings.IsExtensionFlagTrue(HostSettings.ClassicEnabledKey);
        var arenaOn = settings.ArenaEnabled && HnmoSeasonInstance.HasArenaDependencies(s6On, s9On, classicOn);

        var effectiveAdmin = settings.AdminPort > 0 ? settings.AdminPort : fallbackAdminPort;
        var connectPort = settings.ConnectServerPort;

        if (!sharedMode && primarySeason is null)
        {
            settings.IsSeasonNineDataMissing = !seasonNineDataAvailable;
            primarySeason = settings.GetPrimarySeason();
        }

        var primaryAdmin = sharedMode ? effectiveAdmin : effectiveAdmin + HnmoSeasonInstance.AdminPortOffsetFor(primarySeason);
        var primaryConnect = sharedMode ? connectPort : connectPort + HnmoSeasonInstance.PortOffsetFor(primarySeason);

        var realms = new List<RealmPortBinding>(4);
        if (effectiveAdmin > 0)
        {
            if (s6On)
            {
                var s6Offset = HnmoSeasonInstance.AdminPortOffsetFor(HnmoSeasonInstance.SeasonSix, sharedMode);
                realms.Add(new RealmPortBinding(HnmoSeasonInstance.SeasonSix, effectiveAdmin + s6Offset, HnmoSeasonInstance.PortOffsetFor(HnmoSeasonInstance.SeasonSix), splitS6));
            }

            if (s9On)
            {
                realms.Add(new RealmPortBinding(HnmoSeasonInstance.SeasonNine, effectiveAdmin + HnmoSeasonInstance.AdminPortOffsetFor(HnmoSeasonInstance.SeasonNine, sharedMode), HnmoSeasonInstance.SeasonNinePortOffset, true));
            }

            if (arenaOn)
            {
                realms.Add(new RealmPortBinding(HnmoSeasonInstance.Arena, effectiveAdmin + HnmoSeasonInstance.AdminPortOffsetFor(HnmoSeasonInstance.Arena, sharedMode), HnmoSeasonInstance.ArenaPortOffset, true));
            }

            if (classicOn)
            {
                realms.Add(new RealmPortBinding(HnmoSeasonInstance.Classic, effectiveAdmin + HnmoSeasonInstance.AdminPortOffsetFor(HnmoSeasonInstance.Classic, sharedMode), HnmoSeasonInstance.ClassicPortOffset, true));
            }
        }

        var extraAdminPorts = realms
            .Select(r => r.AdminPort)
            .Where(p => p > 0 && (sharedMode || p != primaryAdmin))
            .Distinct()
            .ToArray();

        var tcpPorts = new List<int>(6);
        if (settings.DatabasePort > 0)
        {
            tcpPorts.Add(settings.DatabasePort);
        }

        if (connectPort > 0)
        {
            if (sharedMode)
            {
                // In full-split Shared Host mode, Shared Host owns the single pinned ConnectServerPort.
                tcpPorts.Add(connectPort);
            }
            else
            {
                if (s6On || (!s9On && !classicOn))
                {
                    tcpPorts.Add(connectPort);
                }

                if (s9On)
                {
                    tcpPorts.Add(connectPort + HnmoSeasonInstance.SeasonNinePortOffset);
                }

                if (arenaOn)
                {
                    tcpPorts.Add(connectPort + HnmoSeasonInstance.ArenaPortOffset);
                }

                if (classicOn)
                {
                    tcpPorts.Add(connectPort + HnmoSeasonInstance.ClassicPortOffset);
                }
            }
        }

        return new HostPortTopology(
            sharedMode,
            splitS6,
            primaryAdmin,
            primaryConnect,
            settings.DatabasePort,
            realms,
            tcpPorts.Distinct().ToArray(),
            extraAdminPorts);
    }

    internal static HostPortTopology? TryResolveHostPortTopology(
        string saveDir,
        int baseAdminPort,
        bool? standaloneSharedHostOverride = null,
        bool? splitSeasonSixOverride = null)
    {
        var settingsPath = Path.Combine(saveDir, HostSettingsStore.FileName);
        if (!File.Exists(settingsPath))
        {
            return null;
        }

        var settings = HostSettingsStore.TryLoad(settingsPath);
        return settings is null
            ? null
            : ResolveHostPortTopology(settings, baseAdminPort, standaloneSharedHostOverride, splitSeasonSixOverride);
    }

    internal static (int[] ExtraTcpPorts, int[] ExtraAdminPorts) ResolveExtraHostPorts(string saveDir, int baseAdminPort, UpdatePlan? plan = null)
    {
        if (plan is { ExtraPorts: { Length: > 0 } ep } || plan is { ExtraAdminPorts: { Length: > 0 } eap })
        {
            return (plan?.ExtraPorts ?? [], plan?.ExtraAdminPorts ?? []);
        }

        var topology = TryResolveHostPortTopology(saveDir, baseAdminPort);
        return topology is null
            ? ([], [])
            : (topology.ExtraTcpPorts, topology.ExtraAdminPorts);
    }

    private static Task<bool> IsHealthyAsync(int webPort, int adminPort) => IsHealthyAsync(webPort, adminPort, null, null);

    internal static async Task<bool> IsHealthyAsync(int webPort, int adminPort, IReadOnlyList<int>? extraAdminPorts, IReadOnlyList<int>? optionalTcpPorts)
    {
        var (healthy, _) = await CheckHealthAsync(webPort, adminPort, extraAdminPorts, optionalTcpPorts).ConfigureAwait(false);
        return healthy;
    }

    internal static async Task<(bool Healthy, IReadOnlyList<string> Warnings)> CheckHealthAsync(
        int webPort,
        int adminPort,
        IReadOnlyList<int>? extraAdminPorts,
        IReadOnlyList<int>? optionalTcpPorts)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        try
        {
            var game = (await http.GetAsync($"http://127.0.0.1:{webPort}/health").ConfigureAwait(false)).IsSuccessStatusCode;
            var admin = (int)(await http.GetAsync($"http://127.0.0.1:{adminPort}/").ConfigureAwait(false)).StatusCode < 500;
            if (!game || !admin)
            {
                return (false, []);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return (false, []);
        }

        // Core web + primary/Shared Host admin confirmed first; realm admin panels and optional TCP ports follow.
        var warnings = new List<string>();
        if (extraAdminPorts is not null)
        {
            using var extraHttp = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
            foreach (var extraAdmin in extraAdminPorts)
            {
                if (extraAdmin <= 0)
                {
                    continue;
                }

                try
                {
                    var status = (int)(await extraHttp.GetAsync($"http://127.0.0.1:{extraAdmin}/").ConfigureAwait(false)).StatusCode;
                    if (status >= 500)
                    {
                        warnings.Add($"Warning: secondary realm admin port {extraAdmin} returned HTTP {status}.");
                    }
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
                {
                    warnings.Add($"Warning: secondary realm admin port {extraAdmin} did not respond ({ex.Message}).");
                }
            }
        }

        if (optionalTcpPorts is not null)
        {
            foreach (var tcpPort in optionalTcpPorts)
            {
                if (tcpPort > 0 && !IsListening(tcpPort))
                {
                    warnings.Add($"Warning: optional realm or database TCP port {tcpPort} is not listening.");
                }
            }
        }

        return (true, warnings);
    }

    internal static async Task<FullSplitHealthReport> CheckFullSplitHealthAsync(
        int webPort,
        HostPortTopology topology,
        Func<string, CancellationToken, Task<int>>? probeHttpStatusAsync = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(topology);

        using var ownedHttp = probeHttpStatusAsync is null ? new HttpClient { Timeout = TimeSpan.FromSeconds(3) } : null;
        async Task<int> ProbeAsync(string url, CancellationToken ct)
        {
            if (probeHttpStatusAsync is not null)
            {
                return await probeHttpStatusAsync(url, ct).ConfigureAwait(false);
            }

            try
            {
                return (int)(await ownedHttp!.GetAsync(url, ct).ConfigureAwait(false)).StatusCode;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                return 0;
            }
        }

        // Phase 1: Verify Web + Shared Host (AdminPort + 0) healthy BEFORE probing any realm.
        var webStatus = await ProbeAsync($"http://127.0.0.1:{webPort}/health", cancellationToken).ConfigureAwait(false);
        var sharedStatus = await ProbeAsync($"http://127.0.0.1:{topology.PrimaryAdminPort}/", cancellationToken).ConfigureAwait(false);
        if (webStatus is < 200 or >= 300 || sharedStatus is <= 0 or >= 500)
        {
            return new FullSplitHealthReport(false, [], []);
        }

        // Phase 2: Shared Host is healthy; probe enabled realms in canonical order.
        var realmResults = new List<(string Season, int AdminPort, bool Healthy, string? Warning)>(topology.Realms.Count);
        var warnings = new List<string>();
        foreach (var realm in topology.Realms)
        {
            if (realm.AdminPort <= 0)
            {
                continue;
            }

            var status = await ProbeAsync($"http://127.0.0.1:{realm.AdminPort}/", cancellationToken).ConfigureAwait(false);
            if (status is > 0 and < 500)
            {
                realmResults.Add((realm.Season, realm.AdminPort, true, null));
            }
            else
            {
                var warning = status == 0
                    ? $"Warning: realm '{realm.Season}' admin port {realm.AdminPort} did not respond."
                    : $"Warning: realm '{realm.Season}' admin port {realm.AdminPort} returned HTTP {status}.";
                warnings.Add(warning);
                realmResults.Add((realm.Season, realm.AdminPort, false, warning));
            }
        }

        return new FullSplitHealthReport(true, realmResults, warnings);
    }

    internal static IReadOnlyList<RealmPortBinding> OrderRealmsForStart(IReadOnlyList<RealmPortBinding> realms) =>
        realms
            .OrderBy(r => r.Season == HnmoSeasonInstance.Arena ? 1 : 0)
            .ThenBy(r => r.Season switch
            {
                HnmoSeasonInstance.SeasonSix => 0,
                HnmoSeasonInstance.SeasonNine => 1,
                HnmoSeasonInstance.Classic => 2,
                HnmoSeasonInstance.Arena => 3,
                _ => 4,
            })
            .ToArray();

    internal static IReadOnlyList<RealmPortBinding> OrderRealmsForStop(IReadOnlyList<RealmPortBinding> realms) =>
        realms
            .OrderBy(r => r.Season == HnmoSeasonInstance.Arena ? 0 : 1)
            .ThenBy(r => r.Season switch
            {
                HnmoSeasonInstance.Arena => 0,
                HnmoSeasonInstance.Classic => 1,
                HnmoSeasonInstance.SeasonNine => 2,
                HnmoSeasonInstance.SeasonSix => 3,
                _ => 4,
            })
            .ToArray();

    internal static async Task<OrderedLifecycleResult> StartSharedHostThenRealmsAsync(
        HostPortTopology topology,
        Func<CancellationToken, Task<bool>> startSharedHostAsync,
        Func<CancellationToken, Task<bool>> verifySharedHostHealthyAsync,
        Func<RealmPortBinding, CancellationToken, Task<bool>> startRealmAsync,
        Func<RealmPortBinding, CancellationToken, Task<bool>>? verifyRealmHealthyAsync = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(topology);
        ArgumentNullException.ThrowIfNull(startSharedHostAsync);
        ArgumentNullException.ThrowIfNull(verifySharedHostHealthyAsync);
        ArgumentNullException.ThrowIfNull(startRealmAsync);

        var steps = new List<string>();
        if (!await startSharedHostAsync(cancellationToken).ConfigureAwait(false))
        {
            return new OrderedLifecycleResult(false, steps, "Shared Host failed to start.");
        }

        steps.Add($"start:{SharedHostRealmId}");
        if (!await verifySharedHostHealthyAsync(cancellationToken).ConfigureAwait(false))
        {
            return new OrderedLifecycleResult(false, steps, "Shared Host failed health verification; realms were not started.");
        }

        steps.Add($"healthy:{SharedHostRealmId}");
        foreach (var realm in OrderRealmsForStart(topology.Realms))
        {
            if (!await startRealmAsync(realm, cancellationToken).ConfigureAwait(false))
            {
                return new OrderedLifecycleResult(false, steps, $"Realm '{realm.Season}' failed to start.");
            }

            steps.Add($"start:{realm.Season}");
            if (verifyRealmHealthyAsync is not null)
            {
                if (!await verifyRealmHealthyAsync(realm, cancellationToken).ConfigureAwait(false))
                {
                    return new OrderedLifecycleResult(false, steps, $"Realm '{realm.Season}' failed health verification.");
                }

                steps.Add($"healthy:{realm.Season}");
            }
        }

        return new OrderedLifecycleResult(true, steps);
    }

    internal static async Task<OrderedLifecycleResult> StopRealmsThenSharedHostAsync(
        HostPortTopology topology,
        Func<RealmPortBinding, CancellationToken, Task<bool>> stopRealmAsync,
        Func<CancellationToken, Task<bool>> stopSharedHostAsync,
        bool forceSharedHostStopOnRealmFailure = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(topology);
        ArgumentNullException.ThrowIfNull(stopRealmAsync);
        ArgumentNullException.ThrowIfNull(stopSharedHostAsync);

        var steps = new List<string>();
        var failedRealms = new List<string>();
        foreach (var realm in OrderRealmsForStop(topology.Realms))
        {
            var ok = await stopRealmAsync(realm, cancellationToken).ConfigureAwait(false);
            steps.Add(ok ? $"stop:{realm.Season}" : $"stop-failed:{realm.Season}");
            if (!ok)
            {
                failedRealms.Add(realm.Season);
            }
        }

        if (failedRealms.Count > 0 && !forceSharedHostStopOnRealmFailure)
        {
            return new OrderedLifecycleResult(false, steps, $"Realm(s) did not stop cleanly ({string.Join(", ", failedRealms)}); Shared Host was kept running.");
        }

        var sharedOk = await stopSharedHostAsync(cancellationToken).ConfigureAwait(false);
        steps.Add(sharedOk ? $"stop:{SharedHostRealmId}" : $"stop-failed:{SharedHostRealmId}");
        if (!sharedOk)
        {
            return new OrderedLifecycleResult(false, steps, "Shared Host did not stop cleanly.");
        }

        return failedRealms.Count == 0
            ? new OrderedLifecycleResult(true, steps)
            : new OrderedLifecycleResult(false, steps, $"Realm(s) did not stop cleanly ({string.Join(", ", failedRealms)}).");
    }

    /// <summary>
    /// Whether the new version of an unconfirmed update answered on both of its ports after its installer started it: its
    /// heartbeat, written only after a healthy check (M1), naming the start in the marker. Nothing else counts:
    /// database writes, how long it ran or the time of day never tell a good version.
    /// </summary>
    /// <param name="updateFolder">The update.</param>
    /// <param name="marker">Its marker.</param>
    /// <returns><c>true</c> when it answered.</returns>
    internal static bool HasHealthyHeartbeat(string updateFolder, VerifyMarker marker)
    {
        try
        {
            var heartbeat = Path.Combine(updateFolder, HeartbeatFileName);
            return File.Exists(heartbeat) && long.TryParse(File.ReadAllText(heartbeat).Trim(), out var ticks) && marker.StartedUtcTicks > 0 && ticks == marker.StartedUtcTicks;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static void WriteHeartbeat(string updateFolder, long startedUtcTicks)
    {
        try
        {
            // The start it belongs to (the marker's StartedUtcTicks), compared for equality: no clock is compared (nit b).
            File.WriteAllText(Path.Combine(updateFolder, HeartbeatFileName), startedUtcTicks.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // written again at the next healthy check
        }
    }

    /// <summary>
    /// Whether HNMO still runs in this folder (S1): its web port answers a connection, or a process of the folder lives (not
    /// this one, the tray, an installer copy or the database, which can be left behind on its own).
    /// </summary>
    /// <param name="root">The HNMO folder.</param>
    /// <param name="updateFolder">The update (its plan names the ports).</param>
    /// <param name="plan">The plan, when it can be read.</param>
    /// <returns><c>true</c> while it runs.</returns>
    internal static bool IsHnmoRunning(string root, string updateFolder, out UpdatePlan? plan)
    {
        plan = null;
        try
        {
            plan = JsonSerializer.Deserialize<UpdatePlan>(File.ReadAllText(Path.Combine(updateFolder, "plan.json")));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // no ports to look at: the processes still tell
        }

        return (plan is not null && (PortOwner.ListeningPid(plan.WebPort) is > 0 || IsListening(plan.WebPort))) || HnmoProcessesOf(root).Count > 0;
    }

    /// <summary>The processes running a program of this HNMO folder, but this one, the tray, an installer copy and the database.</summary>
    /// <param name="root">The HNMO folder.</param>
    /// <returns>Their ids.</returns>
    internal static List<int> HnmoProcessesOf(string root)
    {
        var folder = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        string[] left =
        [
            Path.Combine(folder, "launcher") + Path.DirectorySeparatorChar,
            Path.Combine(folder, "app", "launcher") + Path.DirectorySeparatorChar,
            Path.Combine(folder, "save") + Path.DirectorySeparatorChar,
            Path.Combine(folder, "data") + Path.DirectorySeparatorChar,
            Path.Combine(folder, "postgres") + Path.DirectorySeparatorChar,
            Path.Combine(folder, "app", "postgres") + Path.DirectorySeparatorChar,
        ];
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var found = new List<int>();
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    if (process.Id == Environment.ProcessId || process.MainModule?.FileName is not { } file)
                    {
                        continue;
                    }

                    if (file.StartsWith(folder, comparison) && !left.Any(l => file.StartsWith(l, comparison)))
                    {
                        found.Add(process.Id);
                    }
                }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException or UnauthorizedAccessException)
                {
                    // not ours to look at, or gone
                }
            }
        }

        return found;
    }

    /// <summary>
    /// Whether HNMO must not start its game server yet (M1): the old files of an update are back but the save game from
    /// before it isn't: old programs never run on the new version's database. The installer (or the host, on the control
    /// page) restores it, then starts the game server. No Start runs it before that, an installer's either (nit a): the
    /// restore itself marks the save as back (<see cref="SaveRestored"/>).
    /// </summary>
    /// <param name="root">The HNMO folder.</param>
    /// <returns>The backup to restore, or <c>null</c>.</returns>
    internal static string? IsSaveRestorePending(string root)
    {
        try
        {
            var updates = Path.Combine(HnmoUpdater.ResolveDataDir(root), "updates");
            if (!Directory.Exists(updates))
            {
                return null;
            }

            foreach (var folder in Directory.EnumerateDirectories(updates))
            {
                if (ReadVerifyMarker(folder) is { Confirmed: false, Started: true, FilesBack: true, SaveBack: false } marker
                    && HnmoUpdater.ReadVersion(root) == marker.FromVersion
                    && ReadPlan(folder)?.BackupZip is { Length: > 0 } zip)
                {
                    return zip;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }

        return null;
    }

    /// <summary>
    /// A backup was restored through the control page (by the host, or by an installer going back): an update waiting for
    /// its save game from before takes it only when it is that save game (SF2): the plan's backup, or a backup of this
    /// folder made before the update started. Under an installer the marker only says so (<c>SaveBack</c>, so its Start can
    /// run the game server; nit a) and the installer settles it; without one it is settled here.
    /// </summary>
    /// <param name="root">The HNMO folder.</param>
    /// <param name="fileName">The backup restored (in save/backups).</param>
    /// <param name="fromOtherFolder">Whether that backup is another folder's (looked at before the restore).</param>
    /// <returns>Whether an update took it.</returns>
    internal static bool SaveRestored(string root, string fileName, bool fromOtherFolder)
    {
        var updates = Path.Combine(HnmoUpdater.ResolveDataDir(root), "updates");
        var saveDir = HnmoUpdater.ResolveDataDir(root);
        var taken = false;
        if (!Directory.Exists(updates))
        {
            return false;
        }

        var installerRuns = IsRunnerInUse(root);
        foreach (var folder in Directory.EnumerateDirectories(updates))
        {
            if (ReadVerifyMarker(folder) is not { Confirmed: false, Started: true, FilesBack: true, SaveBack: false } marker)
            {
                continue;
            }

            var wanted = ReadPlan(folder)?.BackupZip;
            if (!IsSaveFromBefore(fileName, fromOtherFolder, wanted, marker))
            {
                AppendUpdateLog(saveDir, $"{fileName} was restored, but it isn't the save game from before the update {marker.FromVersion} → {marker.ToVersion} ({wanted ?? "a backup of this folder made before it"}): the game server keeps waiting.");
                continue;
            }

            WriteVerifyMarker(folder, marker with { SaveBack = true });
            taken = true;
            if (installerRuns)
            {
                AppendUpdateLog(saveDir, $"{fileName} (the save game from before the update) is back.");
                continue; // the installer that goes back settles it
            }

            AppendUpdateLog(saveDir, $"The host restored {fileName}, the save game from before the update {marker.FromVersion} → {marker.ToVersion}: it is settled.");
            WriteResult(saveDir, "rolled-back", $"HNMO {marker.FromVersion} is back from the update to {marker.ToVersion}, with the save game from before it ({fileName}).");
            DeleteVerifyState(folder);
        }

        return taken;
    }

    /// <summary>Whether a restored backup is the save game from before an update (SF2).</summary>
    /// <param name="fileName">The backup restored.</param>
    /// <param name="fromOtherFolder">Whether it is another folder's.</param>
    /// <param name="planBackup">The backup the updater made before the update.</param>
    /// <param name="marker">The update's marker.</param>
    /// <returns><c>true</c> for the plan's backup, or a backup of this folder made before the update started.</returns>
    internal static bool IsSaveFromBefore(string fileName, bool fromOtherFolder, string? planBackup, VerifyMarker marker)
    {
        if (planBackup is { Length: > 0 } && string.Equals(fileName, planBackup, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return !fromOtherFolder && marker.StartedUtcTicks > 0 && BackupTimeUtc(fileName) is { } made && made.Ticks < marker.StartedUtcTicks;
    }

    /// <summary>When a backup was made, from its name (hnmo-backup-yyyyMMdd-HHmmss.zip, Sydney time; in the repeated hour the later instant, so such a backup is the harder one to count as made before the update).</summary>
    /// <param name="fileName">The backup's name.</param>
    /// <returns>The time (UTC), or <c>null</c> for another name.</returns>
    internal static DateTime? BackupTimeUtc(string fileName)
    {
        const string Prefix = "hnmo-backup-";
        if (!fileName.StartsWith(Prefix, StringComparison.Ordinal) || !fileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
            || !DateTime.TryParseExact(fileName[Prefix.Length..^4], "yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var local))
        {
            return null;
        }

        var zone = HnmoTime.ResolveZone(null);

        if (zone.IsInvalidTime(local))
        {
            return null;
        }

        // An ambiguous time is read as standard time: the later of the two instants, so "before the update" stays true.
        return TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), zone);
    }

    /// <summary>
    /// What still runs for an update a start can't go back from yet (S1, nit d), for the console and save/logs/update.log:
    /// HNMO's own programs, or another program on HNMO's web port.
    /// </summary>
    /// <param name="root">The HNMO folder.</param>
    /// <param name="updateFolder">The update.</param>
    /// <param name="marker">Its marker.</param>
    /// <returns>The message (also written to update.log).</returns>
    internal static string ReportStillRunning(string root, string updateFolder, VerifyMarker? marker)
    {
        var plan = ReadPlan(updateFolder);
        var ours = HnmoProcessesOf(root);
        var listenerPid = plan is not null ? PortOwner.ListeningPid(plan.WebPort) : null;
        if (ours.Count == 0 && listenerPid is { } ownedPid && PortOwner.IsPidOwnedByFolder(ownedPid, root))
        {
            ours.Add(ownedPid);
        }

        string message;
        if (ours.Count == 0 && plan is not null && (listenerPid is > 0 || IsListening(plan.WebPort)))
        {
            var owner = PortOwner.Describe(plan.WebPort);
            message = $"Port {plan.WebPort} (HNMO's web port) is used by another program{(owner is null ? string.Empty : $": {owner}")}, not by this HNMO. Close it, then start HNMO again"
                + (marker is { FilesBack: false } ? $" (the update {marker.FromVersion} → {marker.ToVersion} isn't confirmed: HNMO then goes back to {marker.FromVersion})." : ".");
        }
        else if (marker is { FilesBack: true })
        {
            var zip = plan?.BackupZip ?? "the backup from before the update";
            message = $"HNMO {marker.FromVersion} is already running in this folder; its game server waits until {zip} (the save game from before the update to {marker.ToVersion}) is restored {RescueText.RestoreEn()}.";
        }
        else
        {
            var names = string.Join(", ", ours.Select(DescribeProcess).Where(n => n is not null));
            message = $"HNMO is still running in this folder ({(names.Length > 0 ? names : $"port {plan?.WebPort}")}) but doesn't answer yet (update {marker?.FromVersion} → {marker?.ToVersion} not confirmed); this start ends. "
                + $"If it never answers, stop it (\"Stop HNMO\", or end those programs) and start again: HNMO then goes back to {marker?.FromVersion}.";
        }

        AppendUpdateLog(HnmoUpdater.ResolveDataDir(root), message);
        return message;
    }

    private static string? DescribeProcess(int id)
    {
        try
        {
            using var process = Process.GetProcessById(id);
            return $"{process.ProcessName} #{id}";
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    private static UpdatePlan? ReadPlan(string updateFolder)
    {
        try
        {
            return JsonSerializer.Deserialize<UpdatePlan>(File.ReadAllText(Path.Combine(updateFolder, "plan.json")));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// The old version was started with its game server held (<see cref="IsSaveRestorePending"/>): once its web part answers,
    /// the save game from before the update is restored, which starts the game server; then it waits for both ports. With
    /// nothing to restore (the new version never started, or restored before) it only waits.
    /// </summary>
    /// <returns><c>false</c> when the save game couldn't be restored (the marker stays as it was).</returns>
    private static async Task<bool> RestoreSaveBeforeGameAsync(UpdatePlan plan, string updateFolder, VerifyMarker marker, string saveDir, Action<string> log)
    {
        if (!marker.Started || marker.SaveBack || plan.BackupZip is not { Length: > 0 } zip)
        {
            if (!await WaitForHnmoAsync(plan.WebPort, plan.AdminPort).ConfigureAwait(false))
            {
                log($"HNMO {plan.FromVersion} didn't start within {StartTimeout.TotalMinutes} minutes after going back: start it again; its files are the ones from before the update.");
            }

            return true;
        }

        if (!await WaitForWebAsync(plan.WebPort).ConfigureAwait(false))
        {
            log($"HNMO {plan.FromVersion} didn't answer within {StartTimeout.TotalMinutes} minutes after going back, so the save game from before ({zip}) isn't restored yet.");
            return false;
        }

        if (!await RestoreAsync(plan.WebPort, zip, saveDir).ConfigureAwait(false))
        {
            log($"The save game from before ({zip}) couldn't be restored by itself: the game server waits; restore it {RescueText.RestoreEn()}.");
            return false;
        }

        WriteVerifyMarker(updateFolder, marker with { SaveBack = true }); // N3: never restored twice
        log($"The save game from before ({zip}) is back, before the game server of HNMO {plan.FromVersion} ran.");
        if (!await WaitForHnmoAsync(plan.WebPort, plan.AdminPort).ConfigureAwait(false))
        {
            log($"HNMO {plan.FromVersion} didn't answer on both ports within {StartTimeout.TotalMinutes} minutes after the restore.");
        }

        return true;
    }

    /// <summary>Puts back every file the journal of <paramref name="updateFolder"/> lists (the journal and the marker stay).</summary>
    /// <param name="root">The HNMO folder.</param>
    /// <param name="updateFolder">The update's folder.</param>
    /// <returns>How many journal entries were undone.</returns>
    internal static int RollBackFiles(string root, string updateFolder)
    {
        if (RollBackFailureForTests is { } failure)
        {
            throw failure;
        }

        var entries = ReadJournal(root, Path.Combine(updateFolder, JournalFileName));
        PutBack(entries);
        return entries.Count;
    }

    /// <summary>Gets or sets a failure <see cref="RollBackFiles"/> throws (tests set it; a Debug build also from <see cref="FailureFromEnvironment"/>).</summary>
    internal static Exception? RollBackFailureForTests { get; set; } = FailureFromEnvironment();

    /// <summary>
    /// The way back made to fail on purpose for an end-to-end test: HNMO_TEST_ROLLBACK_FAILS=1, honoured by a Debug build
    /// only. A Release build (every shipped launcher) never reads it.
    /// </summary>
    /// <returns>The failure, or <c>null</c>.</returns>
    internal static Exception? FailureFromEnvironment()
    {
#if DEBUG
        return Environment.GetEnvironmentVariable("HNMO_TEST_ROLLBACK_FAILS") == "1" ? new IOException("test failure (HNMO_TEST_ROLLBACK_FAILS, Debug build)") : null;
#else
        return null;
#endif
    }

    /// <summary>The message of a start that stops because of an update it can't go back from (M2, N4, S-A): what happened and what to do.</summary>
    /// <param name="root">The HNMO folder.</param>
    /// <param name="updateFolder">The update.</param>
    /// <param name="marker">Its marker (<c>null</c> when it can't be read).</param>
    /// <returns>The message.</returns>
    internal static string GaveUpMessage(string root, string updateFolder, VerifyMarker? marker)
    {
        var markerPath = Path.GetRelativePath(root, Path.Combine(updateFolder, VerifyFileName));
        var updates = Path.Combine("save", "updates");
        var fresh = $"or put a fresh HNMO {marker?.FromVersion ?? "folder of the version from before"} in place and copy this folder's save folder into it, without {updates} (that folder belongs to this one).";
        if (marker is null)
        {
            return $"HNMO can't read {markerPath} of an update it never confirmed running (damaged, or written by a newer HNMO), so it doesn't start (see save/logs/update.log). Put the file back if you have it, {fresh}";
        }

        if (marker.RollBackAttempts < MaxRollBackAttempts)
        {
            return $"HNMO can't tell whether the installer of the update to {marker.ToVersion} still runs (save/updates/runner/{RunnerLockFileName} can't be checked), so it doesn't start. "
                + $"Restart the computer and start HNMO again, {fresh}";
        }

        return $"HNMO couldn't go back from the update to {marker.ToVersion} by itself ({marker.RollBackAttempts} tries; see save/logs/update.log), so it doesn't start. "
            + $"To let it try again at the next start, open {markerPath} and set RollBackAttempts to 0, {fresh}";
    }

    /// <summary>A start that stops because of an update it can't go back from (M2): the message goes to the logs and the update's result.</summary>
    /// <param name="root">The HNMO folder.</param>
    /// <param name="message">The message.</param>
    internal static void ReportStartStopped(string root, string message)
    {
        var saveDir = HnmoUpdater.ResolveDataDir(root);
        try
        {
            AppendUpdateLog(saveDir, message);
            File.AppendAllText(Path.Combine(saveDir, "logs", "launcher.log"), $"{ControlOperations.FormatSydneyTime(DateTimeOffset.UtcNow)} {message}{Environment.NewLine}");
            WriteResult(saveDir, "failed", message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // the console shows it
        }
    }

    /// <summary>
    /// A start that ends because an installer runs (N6 and the way back), unless its lock has been held longer than any
    /// installer works (S2): then it counts as one that can't be checked (GaveUp). Nothing is written while it is younger.
    /// </summary>
    private static (PendingKind Kind, string? Folder, VerifyMarker? Marker) UnderInstaller(string root, string updateFolder, PendingKind kind, VerifyMarker? marker)
        => RunnerLockAge(root) > StuckInstallerAfter ? (PendingKind.GaveUp, updateFolder, marker) : (kind, updateFolder, marker);

    /// <summary>How long the installer's lock has been held: the time it wrote when it took it (or the lock file's own time).</summary>
    /// <param name="root">The HNMO folder.</param>
    /// <returns>The age.</returns>
    internal static TimeSpan RunnerLockAge(string root)
    {
        var runner = Path.Combine(root, "save", "updates", RunnerFolderName);
        try
        {
            var since = Path.Combine(runner, RunnerLockSinceFileName);
            var taken = File.Exists(since) && long.TryParse(File.ReadAllText(since).Trim(), out var ticks)
                ? new DateTime(ticks, DateTimeKind.Utc)
                : File.GetLastWriteTimeUtc(Path.Combine(runner, RunnerLockFileName));
            var age = DateTime.UtcNow - taken;
            return age < -FutureProgressTolerance ? TimeSpan.MaxValue : age; // a time from the future proves nothing (nit c)
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return TimeSpan.Zero;
        }
    }

    /// <summary>S-A: a marker that can't be read, over a journal: a new one from the plan (started, so the save game step is weighed), or <c>null</c>.</summary>
    private static VerifyMarker? RebuildMarker(string updateFolder)
    {
        try
        {
            var plan = JsonSerializer.Deserialize<UpdatePlan>(File.ReadAllText(Path.Combine(updateFolder, "plan.json")));
            if (plan is null)
            {
                return null;
            }

            var startedAt = File.GetLastWriteTimeUtc(Path.Combine(updateFolder, JournalFileName)).Ticks;
            WriteVerifyMarker(updateFolder, VerifyMarker.For(plan, started: true) with { StartedUtcTicks = startedAt });
            AppendUpdateLog(plan.SaveDir ?? HnmoUpdater.ResolveDataDir(plan.Root), $"The marker of the update {plan.FromVersion} → {plan.ToVersion} couldn't be read: a new one was made from its plan, and HNMO goes back.");
            return ReadVerifyMarkerState(updateFolder) is (MarkerState.Ok, { } readBack) ? readBack : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    internal static void AppendUpdateLog(string saveDir, string text)
    {
        try
        {
            Directory.CreateDirectory(Path.Combine(saveDir, "logs"));
            File.AppendAllText(Path.Combine(saveDir, "logs", "update.log"), $"{ControlOperations.FormatSydneyTime(DateTimeOffset.UtcNow)} {text}{Environment.NewLine}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // the result says it too
        }
    }

    /// <summary>
    /// Takes away the installer's copy of the runtime (save/updates/runner/dotnet, <see cref="HnmoUpdater.PrepareRunnerHost"/>)
    /// once no update is in flight and no installer runs (SF5, M1); otherwise it is left for the installer that runs on it.
    /// </summary>
    /// <param name="root">The HNMO folder.</param>
    /// <returns><c>true</c> when it was taken away.</returns>
    internal static bool CleanUpRunnerRuntime(string root)
    {
        var updates = Path.Combine(HnmoUpdater.ResolveDataDir(root), "updates");
        var copy = Path.Combine(updates, RunnerFolderName, "dotnet");
        if (!Directory.Exists(copy)
            || IsRunnerInUse(root)
            || Directory.EnumerateDirectories(updates).Any(d => File.Exists(Path.Combine(d, VerifyFileName)) || File.Exists(Path.Combine(d, JournalFileName))))
        {
            return false;
        }

        try
        {
            Directory.Delete(copy, true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false; // the installer is still finishing: the next start takes it away
        }
    }

    /// <summary>
    /// For a version an installer started: waits for that installer to end (its lock goes), then takes away its runtime copy
    /// (<see cref="CleanUpRunnerRuntime"/>), so it doesn't stay until the next start.
    /// </summary>
    /// <param name="root">The HNMO folder.</param>
    /// <returns>The wait.</returns>
    internal static async Task CleanUpRunnerRuntimeAfterInstallerAsync(string root)
    {
        var until = DateTime.UtcNow.AddHours(1);
        while (IsRunnerInUse(root) && DateTime.UtcNow < until)
        {
            await Task.Delay(2000).ConfigureAwait(false);
        }

        await Task.Delay(2000).ConfigureAwait(false); // the installer's process ends just after it lets go of the lock
        CleanUpRunnerRuntime(root);
    }

    internal const string VerifyFileName = "verify.json";

    /// <summary>The lock an installer (update or way back) holds for its whole life, in its own folder (S1, M1).</summary>
    internal const string RunnerLockFileName = ".in-use";

    /// <summary>The lock a start holds while it checks for an unconfirmed update and starts the way back (S3).</summary>
    internal const string StartLockFileName = ".start.lock";

    /// <summary>The new version's own sign of how long it ran, while unconfirmed (S-E).</summary>
    internal const string HeartbeatFileName = "heartbeat";

    /// <summary>When the installer took its lock (UTC ticks), beside the lock (S2).</summary>
    internal const string RunnerLockSinceFileName = ".in-use.since";

    internal const string RunnerFolderName = "runner";

    /// <summary>Whether a marker is there and can be read.</summary>
    internal enum MarkerState
    {
        /// <summary>No marker.</summary>
        Missing,

        /// <summary>Read.</summary>
        Ok,

        /// <summary>There, but not readable: damaged, or not ours to read.</summary>
        Unreadable,

        /// <summary>Of a newer format than this program knows (N5): never rewritten or undone by it.</summary>
        Newer,
    }

    /// <summary>
    /// The marker of an installed update not yet confirmed running (save/updates/&lt;version&gt;/verify.json, written whole:
    /// a temporary file flushed to the disk, then a move). <see cref="Version"/> is its format. The installer's process id is
    /// for the log only; whether it runs is told by its lock (<see cref="IsRunnerInUse"/>).
    /// </summary>
    /// <param name="Version">The marker format (<see cref="CurrentVersion"/>; a newer one is not read).</param>
    /// <param name="RunnerPid">The installer's process id (information).</param>
    /// <param name="FromVersion">The version updated from.</param>
    /// <param name="ToVersion">The version updated to.</param>
    /// <param name="Started">Whether the new version was started (it may have changed the save game).</param>
    /// <param name="Confirmed">Whether it was seen running (or the way back is done): nothing undoes it, only the clean-up is left (S2).</param>
    /// <param name="RollBackAttempts">How many installers were started to go back (M2).</param>
    /// <param name="FilesBack">Whether the old files are back (the journal was undone).</param>
    /// <param name="SaveBack">Whether the save game from before the update was restored (never twice, N3).</param>
    /// <param name="StartedUtcTicks">When the new version was started (S-E).</param>
    internal sealed record VerifyMarker(int Version, int RunnerPid, string FromVersion, string ToVersion, bool Started, bool Confirmed = false, int RollBackAttempts = 0, bool FilesBack = false, bool SaveBack = false, long StartedUtcTicks = 0)
    {
        /// <summary>The marker format written by this program.</summary>
        internal const int CurrentVersion = 1;

        /// <summary>A new marker for this installer.</summary>
        /// <param name="plan">The update.</param>
        /// <param name="started">Whether the new version was started.</param>
        /// <returns>The marker.</returns>
        internal static VerifyMarker For(UpdatePlan plan, bool started)
            => new(CurrentVersion, Environment.ProcessId, plan.FromVersion, plan.ToVersion, started, StartedUtcTicks: started ? DateTime.UtcNow.Ticks : 0);
    }

    internal static void WriteVerifyMarker(string updateFolder, VerifyMarker marker)
    {
        Directory.CreateDirectory(updateFolder);
        var path = Path.Combine(updateFolder, VerifyFileName);
        var temporary = path + "." + Environment.ProcessId + ".tmp";
        using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(stream, marker);
            stream.Flush(flushToDisk: true); // N5: on the disk before the move makes it the marker
        }

        File.Move(temporary, path, true);
    }

    internal static VerifyMarker? ReadVerifyMarker(string updateFolder) => ReadVerifyMarkerState(updateFolder).Marker;

    internal static (MarkerState State, VerifyMarker? Marker) ReadVerifyMarkerState(string updateFolder)
    {
        var path = Path.Combine(updateFolder, VerifyFileName);
        try
        {
            if (!File.Exists(path))
            {
                return (MarkerState.Missing, null);
            }

            var marker = JsonSerializer.Deserialize<VerifyMarker>(File.ReadAllText(path));
            return marker switch
            {
                { Version: > VerifyMarker.CurrentVersion } => (MarkerState.Newer, null),
                { Version: > 0 } when marker.ToVersion is not null && marker.FromVersion is not null => (MarkerState.Ok, marker),
                _ => (MarkerState.Unreadable, null),
            };
        }
        catch (FileNotFoundException)
        {
            return (MarkerState.Missing, null);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or NotSupportedException)
        {
            return (MarkerState.Unreadable, null);
        }
    }

    /// <summary>
    /// Takes the installer's lock (save/updates/runner/.in-use, nobody else may open it) for the life of the returned stream,
    /// trying for a few seconds (a start may be checking it at that moment, S-C). The system lets go of it when the process
    /// ends in any way (killed, power cut), so a held lock means a live installer.
    /// </summary>
    /// <param name="runnerFolder">The installer's folder.</param>
    /// <returns>The lock, or <c>null</c> when another installer holds it.</returns>
    internal static FileStream? HoldRunnerLock(string runnerFolder)
    {
        var held = HoldLock(Path.Combine(runnerFolder, RunnerLockFileName), TimeSpan.FromSeconds(5), runner: true);
        if (held is not null)
        {
            s_progressFile = Path.Combine(runnerFolder, RunnerLockSinceFileName);
            MarkProgress();
        }

        return held;
    }

    /// <summary>The installer (holding its lock) says it is still moving: the time goes into <see cref="RunnerLockSinceFileName"/> (SF3).</summary>
    internal static void MarkProgress()
    {
        if (s_progressFile is not { } file)
        {
            return;
        }

        try
        {
            File.WriteAllText(file, DateTime.UtcNow.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // the lock file's own time tells it then
        }
    }

    /// <summary>
    /// Whether an installer runs in this HNMO folder: its lock is held (S1). The check opens the file shared (two checks
    /// never collide; a holder that meets a check tries again, <see cref="HoldRunnerLock"/>). A lock that can't be checked
    /// counts as held.
    /// </summary>
    /// <param name="root">The HNMO folder.</param>
    /// <returns><c>true</c> while an installer runs.</returns>
    internal static bool IsRunnerInUse(string root)
    {
        var path = Path.Combine(root, "save", "updates", RunnerFolderName, RunnerLockFileName);
        if (!File.Exists(path))
        {
            return false;
        }

        try
        {
            using var probe = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return false;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true; // held (or not ours to check: as held, so nothing is undone under a live installer)
        }
    }

    /// <summary>
    /// Whether a forward update installer is actively holding the runner lock (excluding post-rollback save restore
    /// of the pending backup zip, which must still be allowed to complete recovery).
    /// </summary>
    internal static bool IsForwardUpdateActive(string root, string? restoringBackupZip = null)
    {
        if (!IsRunnerInUse(root))
        {
            return false;
        }

        try
        {
            if (!string.IsNullOrWhiteSpace(restoringBackupZip)
                && IsSaveRestorePending(root) is { } pendingBackup
                && string.Equals(Path.GetFileName(restoringBackupZip), Path.GetFileName(pendingBackup), StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return true;
        }

        return true;
    }

    /// <summary>
    /// Takes the start lock (save/updates/.start.lock) for the life of the returned stream, waiting up to
    /// <paramref name="wait"/> for another start to let go of it: two starts never both start the way back (S3).
    /// </summary>
    /// <param name="root">The HNMO folder.</param>
    /// <param name="wait">How long to wait for it.</param>
    /// <returns>The lock, or <c>null</c> when another start kept it.</returns>
    internal static FileStream? HoldStartLock(string root, TimeSpan wait) =>
        HoldStartLock(root, wait, out _);

    internal static FileStream? HoldStartLock(string root, TimeSpan wait, out Exception? failure) =>
        HoldLock(Path.Combine(root, "save", "updates", StartLockFileName), wait, out failure);

    internal static bool IsLockContention(Exception ex)
    {
        if (ex is UnauthorizedAccessException or DirectoryNotFoundException or PathTooLongException or DriveNotFoundException)
        {
            return false;
        }

        if (ex is IOException io)
        {
            if (OperatingSystem.IsWindows())
            {
                const int errorSharingViolation = unchecked((int)0x80070020);
                const int errorLockViolation = unchecked((int)0x80070021);
                return io.HResult is errorSharingViolation or errorLockViolation;
            }

            return true;
        }

        return false;
    }

    internal static string FormatStartLockFailureMessage(string root, Exception? failure)
    {
        if (failure is not null && !IsLockContention(failure))
        {
            var lockPath = Path.Combine(root, "save", "updates", StartLockFileName);
            return $"Cannot write the HNMO start lock file '{lockPath}': {failure.Message} (check folder permissions or free disk space). / Không thể ghi tệp khóa khởi động HNMO '{lockPath}': {failure.Message} (hãy kiểm tra quyền thư mục hoặc dung lượng đĩa).";
        }

        return "Another start of HNMO is checking an update right now; this start ends. / Một lần mở HNMO khác đang kiểm tra bản cập nhật; lần mở này dừng.";
    }

    /// <summary>The installer's lock: letting go of it also ends the progress marks.</summary>
    private sealed class RunnerLockStream(string path) : FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None)
    {
        protected override void Dispose(bool disposing)
        {
            s_progressFile = null;
            base.Dispose(disposing);
        }
    }

    private static FileStream? HoldLock(string path, TimeSpan wait, bool runner = false) =>
        HoldLock(path, wait, out _, runner);

    private static FileStream? HoldLock(string path, TimeSpan wait, out Exception? failure, bool runner = false)
    {
        failure = null;
        var until = DateTime.UtcNow + wait;
        while (true)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                return runner ? new RunnerLockStream(path) : new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                failure = ex;
                if (DateTime.UtcNow >= until)
                {
                    return null;
                }
            }

            Thread.Sleep(200);
        }
    }

    /// <summary>
    /// Waits (Windows, at most a minute) until the tray of this HNMO folder has ended: a tray still there when HNMO is
    /// started again would take the new start for a second one and end it, and it holds launcher/* files (S4).
    /// </summary>
    /// <param name="root">The HNMO folder.</param>
    /// <returns>The wait.</returns>
    internal static async Task WaitForTrayToEndAsync(string root)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var name = TrayInstanceKey(root);
        var until = DateTime.UtcNow.AddMinutes(1);
        while (DateTime.UtcNow < until)
        {
            if (!Mutex.TryOpenExisting(name, out var mutex))
            {
                return;
            }

            mutex.Dispose();
            MarkProgress();
            await Task.Delay(500).ConfigureAwait(false);
        }
    }

    /// <summary>The tray's single-instance name for an HNMO folder (the same as TrayState.SingleInstanceKey).</summary>
    /// <param name="root">The HNMO folder.</param>
    /// <returns>The name.</returns>
    internal static string TrayInstanceKey(string root)
    {
        var normalized = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).ToLowerInvariant();
        var hash = Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(normalized)))[..16];
        return $"Local\\HNMO.Tray.{hash}";
    }

    /// <summary>A confirmed update: the journal goes, then the marker, never the other way round (S2).</summary>
    /// <param name="updateFolder">The update's folder.</param>
    private static void FinishConfirmed(string updateFolder)
    {
        TryDelete(Path.Combine(updateFolder, JournalFileName));
        if (!File.Exists(Path.Combine(updateFolder, JournalFileName)))
        {
            TryDelete(Path.Combine(updateFolder, VerifyFileName));
            TryDelete(Path.Combine(updateFolder, HeartbeatFileName)); // its own state goes with the marker
        }
    }

    /// <summary>
    /// The installer's last step, whichever way it went: the marker says "settled" in one step (nothing left to undo, as a
    /// confirmed update), then the journal and the marker go (<see cref="FinishConfirmed"/>).
    /// </summary>
    /// <param name="updateFolder">The update's folder.</param>
    private static void DeleteVerifyState(string updateFolder)
    {
        if (ReadVerifyMarker(updateFolder) is { Confirmed: false } marker)
        {
            try
            {
                WriteVerifyMarker(updateFolder, marker with { Confirmed = true });
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // the deletes below are tried all the same
            }
        }

        FinishConfirmed(updateFolder);
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // left; the next start tries again
        }
    }

    /// <summary>Gets or sets the wait between two tries to replace a locked file (tests shorten it).</summary>
    internal static TimeSpan LockedFileRetryDelay { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Checks a plan before anything is replaced: every staged file has its size and SHA-256, no path leaves the folder or
    /// goes through a link, and a signed plan's manifest still verifies and authorizes every copy and removal.
    /// </summary>
    /// <param name="plan">The plan.</param>
    /// <param name="trust">The signing keys.</param>
    /// <exception cref="UpdateRefusedException">The plan must not be installed.</exception>
    internal static void Preflight(UpdatePlan plan, UpdateTrust trust)
    {
        var isTidyNew = HnmoUpdater.IsTidyManifestFile(plan.NewManifest);
        var protectCopy = isTidyNew || HnmoUpdater.IsTidyLayout(plan.Root);
        var protectRemove = isTidyNew && HnmoUpdater.IsTidyLayout(plan.Root);
        foreach (var file in plan.Copies)
        {
            var target = HnmoUpdater.SafePath(plan.Root, file.Path, protectCopy) ?? throw new UpdateRefusedException($"Unsafe path {file.Path}.");
            if (UpdatePaths.GoesThroughLink(plan.Root, target))
            {
                throw new UpdateRefusedException($"{file.Path} goes through a link out of the HNMO folder.");
            }

            var staged = Path.Combine(plan.StagingFolder, file.Sha256.ToLowerInvariant());
            if (!File.Exists(staged) || new FileInfo(staged).Length != file.Size || !string.Equals(HashOf(staged), file.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new UpdateRefusedException($"The downloaded {file.Path} changed after it was checked; nothing was replaced.");
            }
        }

        foreach (var path in plan.Removes)
        {
            var target = HnmoUpdater.SafePath(plan.Root, path, protectRemove) ?? throw new UpdateRefusedException($"Unsafe path {path}.");
            if (UpdatePaths.GoesThroughLink(plan.Root, target))
            {
                throw new UpdateRefusedException($"{path} goes through a link out of the HNMO folder.");
            }
        }

        if (plan.NewManifestSignature is null)
        {
            if (File.Exists(HnmoUpdater.ResolveInstalledSignaturePath(plan.Root)))
            {
                throw new UpdateRefusedException("An unsigned update can't be installed over a signed HNMO.");
            }

            return;
        }

        var manifest = File.ReadAllBytes(plan.NewManifest ?? throw new UpdateRefusedException("The signed plan has no manifest."));
        if (trust.CheckSignature(manifest, File.ReadAllBytes(plan.NewManifestSignature)) is { } problem)
        {
            throw new UpdateRefusedException($"The update can't be installed: {problem}.");
        }

        var signed = ParsedManifest.TryParse(manifest, out var parseProblem) ?? throw new UpdateRefusedException($"The update can't be installed: {parseProblem}.");
        if (signed.Version != plan.ToVersion)
        {
            throw new UpdateRefusedException("The plan's version is not the signed one.");
        }

        var bySigned = signed.Files.ToDictionary(f => f.Path, StringComparer.Ordinal);
        foreach (var file in plan.Copies)
        {
            if (!bySigned.TryGetValue(file.Path, out var s) || !string.Equals(s.Sha256, file.Sha256, StringComparison.OrdinalIgnoreCase) || s.Size != file.Size || s.Exec != file.Exec)
            {
                throw new UpdateRefusedException($"{file.Path} is not in the signed manifest as planned.");
            }
        }

        if (plan.Removes.Any(bySigned.ContainsKey))
        {
            throw new UpdateRefusedException("The plan takes away a file the signed release keeps.");
        }
    }

    /// <summary>
    /// Puts the planned files in place (after <see cref="Preflight"/>), takes the old ones away and installs the new manifest
    /// (a signed one with its signature, byte for byte). Every step is written to a journal first, so an installer that stops
    /// half-way is undone at the next start (<see cref="RecoverInterrupted"/>). On a failure the old files are put back
    /// before this returns.
    /// </summary>
    /// <param name="plan">The plan.</param>
    /// <param name="trust">The signing keys.</param>
    /// <param name="log">The log.</param>
    /// <param name="keepJournal">Keep the journal after a complete installation (the installer takes it away once the new version runs).</param>
    /// <returns>What was moved (for a rollback when the new version doesn't start).</returns>
    internal static List<(string Target, string? Backup)> ApplyFiles(UpdatePlan plan, UpdateTrust trust, Action<string> log, bool keepJournal = false)
    {
        Preflight(plan, trust);
        var journalPath = Path.Combine(Path.GetDirectoryName(plan.BackupFolder)!, JournalFileName);
        Directory.CreateDirectory(Path.GetDirectoryName(journalPath)!);
        var moved = new List<(string Target, string? Backup)>();
        var journal = new StreamWriter(journalPath, append: false) { AutoFlush = true };
        try
        {
            void Replace(string relative, string target, string? source)
            {
                var backup = File.Exists(target) ? Path.Combine(plan.BackupFolder, relative) : null;
                journal.WriteLine(JsonSerializer.Serialize(new JournalEntry(target, backup)));
                if (backup is not null)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
                    Retry(() => File.Move(target, backup, true));
                }

                moved.Add((target, backup));
                if (source is not null)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    Retry(() => File.Copy(source, target, true));
                }
            }

            var isTidyNew = HnmoUpdater.IsTidyManifestFile(plan.NewManifest);
            var protectCopy = isTidyNew || HnmoUpdater.IsTidyLayout(plan.Root);
            var protectRemove = isTidyNew && HnmoUpdater.IsTidyLayout(plan.Root);
            var copiedIgnoreCase = (OperatingSystem.IsWindows() || OperatingSystem.IsMacOS())
                ? plan.Copies.Select(c => c.Path).ToHashSet(StringComparer.OrdinalIgnoreCase)
                : null;

            foreach (var file in plan.Copies)
            {
                var target = HnmoUpdater.SafePath(plan.Root, file.Path, protectCopy)!;
                Replace(file.Path, target, Path.Combine(plan.StagingFolder, file.Sha256.ToLowerInvariant()));
                SetExecutable(target, file.Exec);
                if (!string.Equals(HashOf(target), file.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException($"{file.Path} doesn't match its hash after it was put in place.");
                }
            }

            foreach (var path in plan.Removes)
            {
                if (copiedIgnoreCase is not null && copiedIgnoreCase.Contains(path))
                {
                    continue; // Windows/macOS case-insensitive FS: Data/packs/... and data/packs/... are the same file.
                }

                var target = HnmoUpdater.SafePath(plan.Root, path, protectRemove);
                if (target is not null && File.Exists(target))
                {
                    Replace(path, target, null);
                }
            }

            if (plan.NewManifest is { } newManifest && File.Exists(newManifest))
            {
                if (isTidyNew)
                {
                    Replace(Path.Combine("app", "manifest.json"), Path.Combine(plan.Root, "app", "manifest.json"), newManifest);
                    var legacyManifest = Path.Combine(plan.Root, "manifest.json");
                    if (File.Exists(legacyManifest))
                    {
                        Replace("manifest.json", legacyManifest, null);
                    }
                }
                else
                {
                    Replace("manifest.json", Path.Combine(plan.Root, "manifest.json"), newManifest);
                    var tidyManifest = Path.Combine(plan.Root, "app", "manifest.json");
                    if (File.Exists(tidyManifest))
                    {
                        Replace(Path.Combine("app", "manifest.json"), tidyManifest, null);
                    }
                }
            }

            if (plan.NewManifestSignature is { } newSignature)
            {
                if (isTidyNew)
                {
                    Replace(Path.Combine("app", HnmoUpdater.SignatureFileName), Path.Combine(plan.Root, "app", HnmoUpdater.SignatureFileName), newSignature);
                    var legacySig = Path.Combine(plan.Root, HnmoUpdater.SignatureFileName);
                    if (File.Exists(legacySig))
                    {
                        Replace(HnmoUpdater.SignatureFileName, legacySig, null);
                    }
                }
                else
                {
                    Replace(HnmoUpdater.SignatureFileName, Path.Combine(plan.Root, HnmoUpdater.SignatureFileName), newSignature);
                    var tidySig = Path.Combine(plan.Root, "app", HnmoUpdater.SignatureFileName);
                    if (File.Exists(tidySig))
                    {
                        Replace(Path.Combine("app", HnmoUpdater.SignatureFileName), tidySig, null);
                    }
                }
            }

            journal.Dispose();
            if (!keepJournal)
            {
                File.Delete(journalPath);
            }

            return moved;
        }
        catch (Exception ex)
        {
            log($"Installing failed ({ex.Message}): putting the old files back.");
            journal.Dispose();
            PutBack(moved);
            File.Delete(journalPath);
            throw;
        }
    }

    /// <summary>
    /// Undoes an installation that stopped half-way (the installer was killed or the computer went off): the journal of an
    /// unfinished update lists every file moved, which goes back. Run when the launcher starts, before anything else.
    /// </summary>
    /// <param name="root">The HNMO folder.</param>
    /// <returns><c>true</c> when something was undone.</returns>
    public static bool RecoverInterrupted(string root)
    {
        var updates = Path.Combine(HnmoUpdater.ResolveDataDir(root), "updates");
        if (!Directory.Exists(updates))
        {
            return false;
        }

        var undone = false;
        foreach (var journalPath in Directory.EnumerateDirectories(updates)
            .Where(d => !File.Exists(Path.Combine(d, VerifyFileName))) // an installer's own update: FindUnconfirmed / the installer
            .Select(d => Path.Combine(d, JournalFileName)).Where(File.Exists))
        {
            var entries = ReadJournal(root, journalPath);

            try
            {
                PutBack(entries);
                File.Delete(journalPath);
                var saveDir = HnmoUpdater.ResolveDataDir(root);
                var log = Path.Combine(saveDir, "logs", "update.log");
                Directory.CreateDirectory(Path.GetDirectoryName(log)!);
                File.AppendAllText(log, $"{ControlOperations.FormatSydneyTime(DateTimeOffset.UtcNow)} An update stopped half-way: {entries.Count} file(s) put back.{Environment.NewLine}");
                WriteResult(saveDir, "rolled-back", "An update stopped half-way and was undone: HNMO runs the version from before it. See save/logs/update.log.");
                undone = true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // left for the next start; HNMO starts as it is
            }
        }

        return undone;
    }

    internal const string JournalFileName = "journal.jsonl";

    /// <summary>The steps of a journal; only paths inside the folder (not the save folder) and backups inside save/updates count.</summary>
    /// <param name="root">The HNMO folder.</param>
    /// <param name="journalPath">The journal.</param>
    /// <returns>The steps, in order.</returns>
    private static List<(string Target, string? Backup)> ReadJournal(string root, string journalPath)
    {
        var entries = new List<(string Target, string? Backup)>();
        if (!File.Exists(journalPath))
        {
            return entries;
        }

        var protectTidyData = HnmoUpdater.IsTidyLayout(root);
        var rootFull = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var saveUpdatesFull = Path.GetFullPath(Path.Combine(HnmoUpdater.ResolveDataDir(root), "updates")).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var dataUpdatesFull = Path.GetFullPath(Path.Combine(root, "data", "updates")).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        foreach (var line in File.ReadAllLines(journalPath))
        {
            try
            {
                var entry = JsonSerializer.Deserialize<JournalEntry>(line);
                if (entry is not null
                    && Path.GetFullPath(entry.Target).StartsWith(rootFull, StringComparison.Ordinal)
                    && !Path.GetFullPath(entry.Target).StartsWith(rootFull + "save" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                    && !(protectTidyData && HnmoUpdater.IsProtectedDataPath(rootFull, Path.GetFullPath(entry.Target)))
                    && (entry.Backup is null
                        || Path.GetFullPath(entry.Backup).StartsWith(saveUpdatesFull, StringComparison.Ordinal)
                        || Path.GetFullPath(entry.Backup).StartsWith(dataUpdatesFull, StringComparison.Ordinal)))
                {
                    entries.Add((entry.Target, entry.Backup));
                }
            }
            catch (JsonException)
            {
                // a line cut off when the installer stopped
            }
        }

        return entries;
    }

    private static void Retry(Action action)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                action();
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < 15)
            {
                Thread.Sleep(LockedFileRetryDelay); // a program still holding the file (Windows) lets go of it
            }
        }
    }

    private static void SetExecutable(string target, bool executable)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        const UnixFileMode Exec = UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;
        var mode = File.GetUnixFileMode(target);
        File.SetUnixFileMode(target, executable ? mode | Exec : mode & ~Exec);
    }

    private static string HashOf(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    internal static void PutBack(List<(string Target, string? Backup)> moved)
    {
        foreach (var (target, backup) in Enumerable.Reverse(moved))
        {
            if (backup is not null && File.Exists(backup))
            {
                Retry(() => File.Move(backup, target, true)); // a launcher/* file the tray still holds lets go (S4)
            }
            else if (backup is null && File.Exists(target))
            {
                Retry(() => File.Delete(target)); // a file the update added
            }
        }
    }

    /// <summary>
    /// Takes away the folders that removed files left empty, from the deepest up, never the HNMO folder itself, the save
    /// folder or anything outside the HNMO folder; a folder that still holds anything (a host's own file) stays.
    /// </summary>
    /// <param name="root">The HNMO folder.</param>
    /// <param name="removed">The manifest paths the update took away.</param>
    /// <returns>How many folders were taken away.</returns>
    internal static int PruneEmptyFolders(string root, IEnumerable<string> removed)
    {
        var rootFull = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var save = rootFull + "save" + Path.DirectorySeparatorChar;
        var protectTidyData = HnmoUpdater.IsTidyLayout(root);
        var folders = new HashSet<string>(StringComparer.Ordinal);
        foreach (var path in removed)
        {
            var full = HnmoUpdater.SafePath(root, path, protectTidyData);
            for (var dir = full is null ? null : Path.GetDirectoryName(full); dir is not null; dir = Path.GetDirectoryName(dir))
            {
                var withSeparator = dir.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                if (!withSeparator.StartsWith(rootFull, StringComparison.Ordinal) || withSeparator.Length <= rootFull.Length
                    || withSeparator.StartsWith(save, StringComparison.OrdinalIgnoreCase)
                    || (protectTidyData && HnmoUpdater.IsProtectedDataPath(rootFull, withSeparator)))
                {
                    break;
                }

                folders.Add(dir);
            }
        }

        var count = 0;
        foreach (var dir in folders.OrderByDescending(d => d.Length))
        {
            try
            {
                if (Directory.Exists(dir) && !UpdatePaths.GoesThroughLink(root, dir) && !Directory.EnumerateFileSystemEntries(dir).Any())
                {
                    Directory.Delete(dir);
                    count++;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // in use or not ours to take: it stays (empty folders are harmless)
            }
        }

        return count;
    }

    private sealed record JournalEntry(string Target, string? Backup);

    /// <summary>
    /// True only for non-packaged (developer / unit-test) builds when <c>HNMO_TEST_SKIP_START_HNMO=1</c> is set.
    /// Packaged and official release builds (<c>HNMO.PackagedBuild=true</c>) always ignore this variable.
    /// </summary>
    internal static bool ShouldSkipStartHnmoForTests(bool? isPackagedBuildOverride = null)
    {
        if (isPackagedBuildOverride ?? IsPackagedBuild())
        {
            return false;
        }

        return Environment.GetEnvironmentVariable("HNMO_TEST_SKIP_START_HNMO") == "1";
    }

    private static bool IsPackagedBuild()
    {
        foreach (var attr in System.Reflection.CustomAttributeExtensions.GetCustomAttributes<System.Reflection.AssemblyMetadataAttribute>(typeof(UpdateApplier).Assembly))
        {
            if (string.Equals(attr.Key, "HNMO.PackagedBuild", StringComparison.Ordinal))
            {
                return string.Equals(attr.Value, "true", StringComparison.OrdinalIgnoreCase);
            }
        }

        return false;
    }

    private static void StartHnmo(string root)
    {
        if (StartHnmoForTests is { } startForTests)
        {
            startForTests(root);
            return;
        }

        if (ShouldSkipStartHnmoForTests())
        {
            return;
        }

        ProcessStartInfo start;
        if (OperatingSystem.IsWindows())
        {
            var tidyVbs = Path.Combine(root, "app", "launcher", "start-hidden.vbs");
            var tidyExe = Path.Combine(root, "HNMO Server.exe");
            if (File.Exists(tidyVbs))
            {
                start = new ProcessStartInfo("wscript.exe") { ArgumentList = { tidyVbs } };
            }
            else if (File.Exists(tidyExe))
            {
                start = new ProcessStartInfo(tidyExe);
            }
            else
            {
                // As a double-click on "Start HNMO.bat": the tray icon, no window.
                start = new ProcessStartInfo("wscript.exe") { ArgumentList = { Path.Combine(root, "launcher", "start-hidden.vbs") } };
            }
        }
        else
        {
            var tidySh = Path.Combine(root, "app", "start-hnmo.sh");
            start = new ProcessStartInfo(File.Exists(tidySh) ? tidySh : Path.Combine(root, "start-hnmo.sh"));
        }

        start.WorkingDirectory = root;
        start.UseShellExecute = false;
        start.CreateNoWindow = true;
        Process.Start(start);
    }

    private static async Task WaitForExitAsync(int processId)
    {
        MarkProgress(); // at most 3 minutes without a mark
        if (processId <= 0)
        {
            return;
        }

        try
        {
            using var process = Process.GetProcessById(processId);
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or OperationCanceledException or System.ComponentModel.Win32Exception)
        {
            // already gone, access-denied on exited handle, or it took too long: the port check follows
        }
    }

    private static async Task WaitForPortsFreeAsync(params int[] ports)
    {
        var until = DateTime.UtcNow.AddMinutes(2);
        while (DateTime.UtcNow < until && ports.Any(IsListening))
        {
            MarkProgress();
            await Task.Delay(1000).ConfigureAwait(false);
        }
    }

    private static bool IsListening(int port)
    {
        try
        {
            return Task.Run(() => LocalPortProbe.IsOpenAsync("127.0.0.1", port, TimeSpan.FromMilliseconds(300), CancellationToken.None)).GetAwaiter().GetResult();
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static async Task<bool> WaitForWebAsync(int webPort)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        var until = DateTime.UtcNow + StartTimeout;
        while (DateTime.UtcNow < until)
        {
            MarkProgress();
            await Task.Delay(StartHnmoForTests is null ? 3000 : 100).ConfigureAwait(false);
            try
            {
                if ((await http.GetAsync($"http://127.0.0.1:{webPort}/health").ConfigureAwait(false)).IsSuccessStatusCode)
                {
                    return true;
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                // not yet
            }
        }

        return false;
    }

    private static Task<bool> WaitForHnmoAsync(
        int webPort,
        int adminPort,
        IReadOnlyList<int>? extraAdminPorts = null,
        IReadOnlyList<int>? optionalTcpPorts = null,
        Action<string>? log = null)
    {
        return WaitForHnmoCoreAsync(webPort, adminPort, extraAdminPorts, optionalTcpPorts, log);
    }

    private static async Task<bool> WaitForHnmoCoreAsync(
        int webPort,
        int adminPort,
        IReadOnlyList<int>? extraAdminPorts,
        IReadOnlyList<int>? optionalTcpPorts,
        Action<string>? log)
    {
        var until = DateTime.UtcNow + StartTimeout;
        while (DateTime.UtcNow < until)
        {
            MarkProgress();
            await Task.Delay(StartHnmoForTests is null ? 3000 : 100).ConfigureAwait(false);
            var (healthy, warnings) = await CheckHealthAsync(webPort, adminPort, extraAdminPorts, optionalTcpPorts).ConfigureAwait(false);
            if (healthy)
            {
                if (log is not null)
                {
                    foreach (var warning in warnings)
                    {
                        log(warning);
                    }
                }

                return true;
            }
        }

        return false;
    }

    private static async Task StopHnmoAsync(int webPort, string saveDir, params int[] portsToFree)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        UpdaterHostToken.Add(http, saveDir);
        var shutdownSucceeded = false;
        try
        {
            using var response = await http.PostAsync($"http://127.0.0.1:{webPort}/api/control/shutdown?update=1", null).ConfigureAwait(false);
            shutdownSucceeded = response.IsSuccessStatusCode;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            // not running
        }

        if (!shutdownSucceeded && TryResolveHostPortTopology(saveDir, 0) is { StandaloneSharedHostMode: true } topology)
        {
            // Best-effort realm save-players notice before Shared Host ports drain when control endpoint was unreachable.
            foreach (var realm in OrderRealmsForStop(topology.Realms))
            {
                try
                {
                    await http.PostAsJsonAsync($"http://127.0.0.1:{realm.AdminPort}{LauncherHostUpdateActions.NoticePath}", new { minutesLeft = 0, savePlayers = true }).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
                {
                    // best effort
                }
            }
        }

        await WaitForPortsFreeAsync(portsToFree.Length > 0 ? portsToFree : [webPort]).ConfigureAwait(false);
    }

    private static async Task<bool> RestoreAsync(int webPort, string zip, string saveDir)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        UpdaterHostToken.Add(http, saveDir);
        try
        {
            if (!await PostRollbackRestoreAsync(http, webPort, zip).ConfigureAwait(false))
            {
                return false;
            }

            using var start = await http.PostAsync($"http://127.0.0.1:{webPort}/api/control/start?{ControlEndpoints.KeepLockQueryName}=1", null).ConfigureAwait(false);
            return start.IsSuccessStatusCode
                || (await start.Content.ReadAsStringAsync().ConfigureAwait(false)).Contains($"\"{GameLauncher.HostLockedMessageKey}\"", StringComparison.Ordinal);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return false;
        }
    }

    /// <summary>
    /// Asks the running HNMO to restore the backup the updater made before the update. It is this folder's own backup, so
    /// it takes the backup's identity: a folder whose install id went missing during the update (and so would count the
    /// backup as another folder's) is still rolled back, with its own id.
    /// </summary>
    /// <param name="http">A client with the host secret.</param>
    /// <param name="webPort">The launcher's port.</param>
    /// <param name="zip">The backup's file name in save/backups.</param>
    /// <returns>Whether the restore succeeded, its database included.</returns>
    internal static async Task<bool> PostRollbackRestoreAsync(HttpClient http, int webPort, string zip)
    {
        // i273: the way back restores the backup from before the update even when the new version made a realm database
        // that backup lacks (the old version never uses it), so it never stops on the missing-realm question.
        using var restore = await http.PostAsJsonAsync($"http://127.0.0.1:{webPort}/api/control/restore", new { FileName = zip, InstallId = "takeBackup", AllowMissingRealms = true, AllowLegacyUnverified = true }).ConfigureAwait(false);
        if (!restore.IsSuccessStatusCode)
        {
            return false;
        }

        // SF1: the files alone (a backup without its database dump: 200 with dbRestored false) are no way back.
        try
        {
            using var answer = JsonDocument.Parse(await restore.Content.ReadAsStringAsync().ConfigureAwait(false));
            return answer.RootElement.TryGetProperty("dbRestored", out var db) && db.ValueKind == JsonValueKind.True;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static void WriteDoneResult(string saveDir, string? version)
    {
        var (message, messageKey) = HnmoUpdater.FormatDoneResult(version, WorldDataMoveState.Read(saveDir));
        WriteResult(saveDir, "done", message, messageKey);
    }

    private static void WriteResult(string saveDir, string state, string message, string? messageKey = null)
    {
        var folder = Path.Combine(saveDir, "updates");
        Directory.CreateDirectory(folder);
        // Whole or not at all: the running HNMO may read it at any moment (ReadLastResult).
        var file = Path.Combine(folder, "last.json");
        var temporary = file + "." + Environment.ProcessId + ".tmp";
        var effectiveKey = messageKey ?? (string.Equals(state, "rolled-back", StringComparison.Ordinal) ? "rolledBack" : null);
        File.WriteAllText(temporary, JsonSerializer.Serialize(new { state, message, messageKey = effectiveKey, at = DateTimeOffset.UtcNow }));
        File.Move(temporary, file, overwrite: true);
    }
}

/// <summary>The host secret for the launcher's control API, as the updater and its installing copy send it (i072).</summary>
internal static class UpdaterHostToken
{
    // The launcher's control API needs the host secret (i072). The running HNMO keeps it in save/host-setup.token and makes a
    // new one at each start, so it is read at the time of each call (after a restart the old one no longer works).
    internal static string? Read(string saveDir)
    {
        // The file first: the copy that installs an update outlives the HNMO that started it, so the secret it inherited
        // in its environment is the old one once HNMO has started again.
        try
        {
            if (HNMO.Web.HostLauncherSessionRecovery.ReadLatestHostToken(saveDir) is { } token)
            {
                return token;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        return Environment.GetEnvironmentVariable(HostSetupSecret.EnvironmentVariableName) is { Length: > 0 } fromEnvironment
            ? fromEnvironment
            : null;
    }

    internal static void Add(HttpClient http, string saveDir)
    {
        if (Read(saveDir) is { } token)
        {
            http.DefaultRequestHeaders.TryAddWithoutValidation(HostSetupSecret.HeaderName, token);
        }
    }

    internal static void Add(HttpRequestMessage request, string saveDir)
    {
        if (Read(saveDir) is { } token)
        {
            request.Headers.TryAddWithoutValidation(HostSetupSecret.HeaderName, token);
        }
    }
}
