// <copyright file="HostSettingsService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.IO;
using System.Threading;
using System.Threading.Tasks;
using HNMO.GameLogic;
using HNMO.Integrity;
using HNMO.Interfaces;

/// <summary>
/// Reads, validates, and updates <see cref="HostSettings"/> and the player license for the admin panel.
/// </summary>
public interface IHostSettingsService
{
    /// <summary>
    /// Gets the resolved path to <c>save/hnmo-settings.json</c>.
    /// </summary>
    string SettingsFilePath { get; }

    /// <summary>
    /// Loads the current <see cref="HostSettings"/>.
    /// </summary>
    /// <returns>The loaded settings.</returns>
    HostSettings Load();

    /// <summary>Loads the settings to change something in them and save them at once.</summary>
    /// <returns>The settings.</returns>
    HostSettings LoadToSave() => this.Load();

    /// <summary>
    /// Validates the given <see cref="HostSettings"/>.
    /// </summary>
    /// <param name="settings">The settings to validate.</param>
    /// <param name="currentlyBoundPorts">Ports already bound by the running instance.</param>
    /// <returns>Validation error messages, or an empty list if valid.</returns>
    IReadOnlyList<string> Validate(HostSettings settings, IReadOnlySet<int>? currentlyBoundPorts = null);

    /// <summary>
    /// Gets a value indicating whether this host folder has a verified HNMO Hub account link
    /// unlocking all 4 concurrent playable seasons beyond the 1-season unlinked limit.
    /// </summary>
    /// <returns><see langword="true"/> when verified Hub-linked; otherwise <see langword="false"/>.</returns>
    bool IsHubAccountLinked() => false;

    /// <summary>
    /// Saves the settings atomically and optionally updates the PostgreSQL password.
    /// </summary>
    /// <param name="settings">The settings to save.</param>
    /// <param name="newDatabasePassword">Optional new database password.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task representing the asynchronous save.</returns>
    Task SaveAsync(HostSettings settings, string? newDatabasePassword, CancellationToken cancellationToken = default);

    /// <summary>
    /// Inspects the active player license file.
    /// </summary>
    /// <param name="configuredPath">The configured license file path.</param>
    /// <returns>The license status summary.</returns>
    LicenseStatusInfo GetLicenseStatus(string? configuredPath);

    /// <summary>Checks a license file's content before it is saved.</summary>
    /// <param name="content">The file's content.</param>
    /// <returns>What it would give.</returns>
    LicenseStatusInfo CheckLicense(byte[] content) => new(10, "Not checked.", string.Empty, string.Empty, true);

    /// <summary>Applies the saved license to the running server without a restart.</summary>
    /// <param name="configuredPath">The configured license file path.</param>
    /// <returns>The license now in use.</returns>
    LicenseStatusInfo ApplyLicense(string? configuredPath) => this.GetLicenseStatus(configuredPath);

    /// <summary>
    /// Stores a license as the one of this folder.
    /// </summary>
    /// <param name="content">The raw license file bytes.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    Task SaveLicenseAsync(byte[] content, CancellationToken cancellationToken = default);

    /// <summary>Updates <see cref="HostSettings.OpenBrowserUrl"/> to the confirmed HTTPS domain URL.</summary>
    /// <param name="publicDomainUrl">Normalized HTTPS domain URL.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the asynchronous update.</returns>
    async Task ApplyDomainOpenBrowserUrlAsync(string publicDomainUrl, CancellationToken cancellationToken = default)
    {
        var normalized = HostSettings.NormalizePublicDomainUrl(publicDomainUrl);
        if (normalized.Length == 0)
        {
            return;
        }

        var settings = this.Load();
        settings.OpenBrowserUrl = normalized + "/";
        await this.SaveAsync(settings, null, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Updates <see cref="HostSettings.PublicAddress"/> (and optional raw TCP <see cref="HostSettings.GameAddress"/>) after domain checks pass.</summary>
    /// <param name="publicDomainUrl">Normalized HTTPS domain URL.</param>
    /// <param name="tcpGameAddress">Optional raw TCP game address (<c>ServerIP</c>).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the asynchronous update.</returns>
    async Task ApplyDomainClientDownloadLinksAsync(string publicDomainUrl, string? tcpGameAddress = null, CancellationToken cancellationToken = default)
    {
        var normalized = HostSettings.NormalizePublicDomainUrl(publicDomainUrl);
        if (normalized.Length == 0 || !Uri.TryCreate(normalized, UriKind.Absolute, out var uri))
        {
            return;
        }

        var settings = this.Load();
        settings.PublicDomainUrl = normalized;
        settings.PublicAddress = uri.Host;
        if (tcpGameAddress is not null && HostSettingsValidator.IsValidGameAddress(tcpGameAddress))
        {
            settings.GameAddress = tcpGameAddress.Trim();
        }

        await this.SaveAsync(settings, null, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Updates the shared <see cref="HostBrandSettings.WebsiteLink"/> to the confirmed HTTPS domain URL.</summary>
    /// <param name="publicDomainUrl">Normalized HTTPS domain URL.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the asynchronous update.</returns>
    async Task ApplyDomainWebsiteLinkAsync(string publicDomainUrl, CancellationToken cancellationToken = default)
    {
        var normalized = HostSettings.NormalizePublicDomainUrl(publicDomainUrl);
        if (normalized.Length == 0)
        {
            return;
        }

        var settings = this.Load();
        settings.Brand ??= new HostBrandSettings();
        settings.Brand.WebsiteLink = normalized + "/";
        await this.SaveAsync(settings, null, cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>
/// Default <see cref="IHostSettingsService"/> backed by <see cref="HostSettingsStore"/>.
/// </summary>
public sealed class HostSettingsService : IHostSettingsService
{
    private readonly string _baseDirectory;
    private readonly IHostLicenseProvider? _licenseProvider;
    private readonly IDatabasePasswordUpdater? _passwordUpdater;
    private readonly HostBrandState? _brandState;
    private readonly Func<bool>? _isHubLinkedProvider;

    /// <summary>
    /// Initializes a new instance of the <see cref="HostSettingsService"/> class.
    /// </summary>
    /// <param name="licenseProvider">Optional license provider.</param>
    /// <param name="passwordUpdater">Optional database password updater.</param>
    /// <param name="brandState">Optional shared brand cache to invalidate on save.</param>
    /// <param name="isHubLinkedProvider">Optional delegate overriding Hub-link detection in tests.</param>
    [Microsoft.Extensions.DependencyInjection.ActivatorUtilitiesConstructor]
    public HostSettingsService(
        IHostLicenseProvider? licenseProvider = null,
        IDatabasePasswordUpdater? passwordUpdater = null,
        HostBrandState? brandState = null,
        Func<bool>? isHubLinkedProvider = null)
        : this(AppContext.BaseDirectory, licenseProvider, passwordUpdater, brandState, isHubLinkedProvider)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="HostSettingsService"/> class.
    /// </summary>
    /// <param name="baseDirectory">The server application base directory.</param>
    /// <param name="licenseProvider">Optional license provider.</param>
    /// <param name="passwordUpdater">Optional database password updater.</param>
    /// <param name="brandState">Optional shared brand cache to invalidate on save.</param>
    /// <param name="isHubLinkedProvider">Optional delegate overriding Hub-link detection in tests.</param>
    public HostSettingsService(
        string baseDirectory,
        IHostLicenseProvider? licenseProvider = null,
        IDatabasePasswordUpdater? passwordUpdater = null,
        HostBrandState? brandState = null,
        Func<bool>? isHubLinkedProvider = null)
    {
        this._baseDirectory = baseDirectory;
        this._licenseProvider = licenseProvider;
        this._passwordUpdater = passwordUpdater;
        this._brandState = brandState;
        this._isHubLinkedProvider = isHubLinkedProvider;
        this.SettingsFilePath = HostSettingsStore.ResolveDefaultPath(baseDirectory);
        _ = HostSettingsRestartRules.GetOrCaptureProcessBaseline(this, this.Load);
    }

    /// <inheritdoc />
    public string SettingsFilePath { get; }

    /// <inheritdoc />
    public HostSettings Load()
    {
        var webAppSettings = Path.GetFullPath(Path.Combine(this._baseDirectory, "..", "web", "appsettings.json"));
        var connectionXml = Path.Combine(this._baseDirectory, "ConnectionSettings.xml");
        try
        {
            return HostSettingsStore.LoadOrMigrate(this.SettingsFilePath, webAppSettings, connectionXml);
        }
        catch (HostSettingsUnreadableException) when (HostSettingsStore.TryLoad(this.SettingsFilePath) is not null)
        {
            // The pages go on with the settings this server last read; the layout says that the file can't be read, and
            // saving is refused until it can.
            return HostSettingsStore.TryLoad(this.SettingsFilePath)!;
        }
    }

    /// <inheritdoc />
    public HostSettings LoadToSave() => HostSettingsStore.LoadToSave(this.SettingsFilePath);

    /// <inheritdoc />
    public bool IsHubAccountLinked()
    {
        if (this._isHubLinkedProvider is not null)
        {
            return this._isHubLinkedProvider();
        }

        var saveDir = Path.GetDirectoryName(this.SettingsFilePath);
        return !string.IsNullOrWhiteSpace(saveDir) && new SeasonAdmissionService(saveDir).GetLinkStatus().IsLinked;
    }

    /// <inheritdoc />
    public IReadOnlyList<string> Validate(HostSettings settings, IReadOnlySet<int>? currentlyBoundPorts = null)
    {
        var isLinked = this.IsHubAccountLinked();
        var saveDir = Path.GetDirectoryName(this.SettingsFilePath);
        var allowSeveral = !string.IsNullOrWhiteSpace(saveDir)
            ? HNMO.Integrity.SavedHostRules.IsSeveralSeasonsAllowed(saveDir, isLinked)
            : isLinked;
        return HostSettingsValidator.Validate(
            settings,
            checkPortAvailability: true,
            currentlyBoundPorts: currentlyBoundPorts,
            isHubLinked: isLinked,
            severalSeasonsAllowed: allowSeveral);
    }

    /// <inheritdoc />
    public async Task SaveAsync(HostSettings settings, string? newDatabasePassword, CancellationToken cancellationToken = default)
    {
        // Before the database password changes: with the new one not saved, nobody could start HNMO any more.
        HostSettingsStore.ThrowIfNotSavable(this.SettingsFilePath, settings);
        if (!string.IsNullOrWhiteSpace(newDatabasePassword))
        {
            if (this._passwordUpdater is null)
            {
                var isVi = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);
                throw new HostVisibleException(isVi
                    ? "Chỉ hỗ trợ đổi mật khẩu cơ sở dữ liệu khi chạy qua HNMO.Startup."
                    : "Changing the database password is only supported when running through HNMO.Startup.");
            }

            await this._passwordUpdater.UpdatePasswordAsync(settings, newDatabasePassword, cancellationToken).ConfigureAwait(false);
            settings.DatabasePassword = newDatabasePassword;
        }

        settings.PostgresPath = settings.PostgresPath?.Trim() ?? string.Empty;
        SyncWebUrlsPort(settings);
        AutoFillAddressesFromDomain(settings);
        HostSettingsStore.Save(this.SettingsFilePath, settings);
        if (!string.IsNullOrWhiteSpace(newDatabasePassword)
            && !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("DB_ADMIN_PW")))
        {
            Environment.SetEnvironmentVariable("DB_ADMIN_PW", newDatabasePassword);
        }

        this._brandState?.Invalidate();
    }

    internal static void AutoFillAddressesFromDomain(HostSettings settings)
    {
        var normalized = HostSettings.NormalizePublicDomainUrl(settings.PublicDomainUrl);
        if (normalized.Length == 0 || !Uri.TryCreate(normalized, UriKind.Absolute, out var domainUri))
        {
            return;
        }

        settings.PublicDomainUrl = normalized;
        if (string.IsNullOrWhiteSpace(settings.PublicAddress)
            || string.Equals(settings.PublicAddress.Trim(), "localhost", StringComparison.OrdinalIgnoreCase)
            || string.Equals(settings.PublicAddress.Trim(), "127.0.0.1", StringComparison.Ordinal))
        {
            settings.PublicAddress = domainUri.Host;
        }

        if (string.IsNullOrWhiteSpace(settings.OpenBrowserUrl)
            || settings.OpenBrowserUrl.Contains("localhost", StringComparison.OrdinalIgnoreCase)
            || settings.OpenBrowserUrl.Contains("127.0.0.1", StringComparison.Ordinal))
        {
            settings.OpenBrowserUrl = normalized + "/";
        }
    }

    private static void SyncWebUrlsPort(HostSettings settings)
    {
        if (string.IsNullOrWhiteSpace(settings.WebUrls) || settings.WebPort is < 1 or > 65535)
        {
            return;
        }

        var parts = settings.WebUrls.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length != 1)
        {
            return;
        }

        var raw = parts[0];
        var schemeEnd = raw.IndexOf("://", StringComparison.Ordinal);
        if (schemeEnd < 0)
        {
            return;
        }

        var colon = raw.LastIndexOf(':');
        if (colon > schemeEnd + 2 && int.TryParse(raw[(colon + 1)..].TrimEnd('/'), out _))
        {
            settings.WebUrls = $"{raw[..colon]}:{settings.WebPort}";
        }
    }

    /// <inheritdoc />
    public LicenseStatusInfo GetLicenseStatus(string? configuredPath)
    {
        if (this._licenseProvider is not null)
        {
            return this._licenseProvider.GetStatus(configuredPath);
        }

        var exists = FolderLicence.Read(FolderLicence.OldFiles(this._baseDirectory, configuredPath), out _) is not null;
        return new LicenseStatusInfo(10, exists ? "License file found (restart to apply)." : "Default limit (up to 10 players).", Environment.MachineName, string.Empty, exists);
    }

    /// <inheritdoc />
    public LicenseStatusInfo CheckLicense(byte[] content) =>
        this._licenseProvider?.Check(content) ?? new LicenseStatusInfo(10, "The license can't be checked here.", Environment.MachineName, string.Empty, false);

    /// <inheritdoc />
    public LicenseStatusInfo ApplyLicense(string? configuredPath) =>
        this._licenseProvider?.Apply(configuredPath) ?? this.GetLicenseStatus(configuredPath);

    /// <inheritdoc />
    public Task SaveLicenseAsync(byte[] content, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        FolderLicence.Store(System.Text.Encoding.UTF8.GetString(content));
        return Task.CompletedTask;
    }
}
