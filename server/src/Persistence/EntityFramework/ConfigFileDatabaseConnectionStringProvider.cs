// <copyright file="ConfigFileDatabaseConnectionStringProvider.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.IO;
using System.Threading;
using System.Xml;
using System.Xml.Serialization;
using HNMO.Interfaces;
using Microsoft.EntityFrameworkCore;
using Npgsql;

/// <summary>
/// Implementation of <see cref="IDatabaseConnectionSettingProvider"/> which takes the connection strings out of
/// a configuration file, usually <c>ConnectionSettings.xml</c>.
/// The settings can be influenced by the environment variables <c>DB_HOST</c>, <c>DB_ADMIN_USER</c> and <c>DB_ADMIN_PW</c>.
/// </summary>
public class ConfigFileDatabaseConnectionStringProvider : IDatabaseConnectionSettingProvider
{
    private readonly string _fileName;

    private readonly object _settingsLock = new();

    private IDictionary<Type, ConnectionSetting>? _settings;

    private string? _loadedStamp;

    /// <summary>
    /// Initializes a new instance of the <see cref="ConfigFileDatabaseConnectionStringProvider"/> class.
    /// </summary>
    public ConfigFileDatabaseConnectionStringProvider()
        : this("ConnectionSettings.xml")
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="ConfigFileDatabaseConnectionStringProvider"/> class.
    /// </summary>
    /// <param name="fileName">Name of the file.</param>
    public ConfigFileDatabaseConnectionStringProvider(string fileName)
    {
        this._fileName = fileName;
    }

    /// <inheritdoc />
    public Task? Initialization { get; private set; }

    /// <inheritdoc />
    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        this.Initialization = Task.Run(() => this.GetOrReloadSettings(clearPoolsOnChange: false), cancellationToken);
        await this.Initialization.ConfigureAwait(false);
        ConnectionConfigurator.Initialize(this);
    }

    /// <inheritdoc />
    public void Reload()
    {
        lock (this._settingsLock)
        {
            this._settings = null;
            this._loadedStamp = null;
        }
    }

    /// <inheritdoc />
    public ConnectionSetting GetConnectionSetting<TContextType>()
        where TContextType : DbContext
    {
        return this.GetConnectionSetting(typeof(TContextType));
    }

    /// <inheritdoc />
    public ConnectionSetting GetConnectionSetting(Type contextType)
    {
        if (this.GetOrReloadSettings(clearPoolsOnChange: true).TryGetValue(contextType, out var result))
        {
            return result;
        }

        throw new ArgumentException("DB Configuration not found for type {0}", contextType.FullName);
    }

    private IDictionary<Type, ConnectionSetting> GetOrReloadSettings(bool clearPoolsOnChange)
    {
        var baseDirectory = ResolveBaseDirectory();
        var settingsPath = HostSettingsStore.ResolveDefaultPath(baseDirectory);
        var stamp = BuildSettingsStamp(settingsPath);
        bool clearPools;
        IDictionary<Type, ConnectionSetting> snapshot;
        lock (this._settingsLock)
        {
            if (this._settings is not null && string.Equals(stamp, this._loadedStamp, StringComparison.Ordinal))
            {
                return this._settings;
            }

            var wasLoaded = this._settings is not null;
            snapshot = this.LoadSettings(baseDirectory, settingsPath);
            this._settings = snapshot;
            this._loadedStamp = stamp;
            clearPools = clearPoolsOnChange && wasLoaded;
        }

        if (clearPools)
        {
            NpgsqlConnection.ClearAllPools();
        }

        return snapshot;
    }

    private static string ResolveBaseDirectory()
    {
#pragma warning disable IL3000
        var assemblyLocation = typeof(ConnectionConfigurator).Assembly.Location;
#pragma warning restore IL3000
        return string.IsNullOrEmpty(assemblyLocation)
            ? AppContext.BaseDirectory
            : Path.GetDirectoryName(new Uri(assemblyLocation).LocalPath)!;
    }

    private static string BuildSettingsStamp(string settingsPath)
    {
        var exists = File.Exists(settingsPath);
        var mtimeTicks = exists ? File.GetLastWriteTimeUtc(settingsPath).Ticks : 0L;
        var length = exists ? new FileInfo(settingsPath).Length : 0L;
        return string.Concat(
            HostSettingsStore.SaveSequence.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "|",
            settingsPath,
            "|",
            exists ? "1" : "0",
            "|",
            mtimeTicks.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "|",
            length.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "|",
            Environment.GetEnvironmentVariable("HNMO_SEASON") ?? string.Empty,
            "|",
            Environment.GetEnvironmentVariable("DB_HOST") ?? string.Empty,
            "|",
            Environment.GetEnvironmentVariable("DB_ADMIN_USER") ?? string.Empty,
            "|",
            Environment.GetEnvironmentVariable("DB_ADMIN_PW") ?? string.Empty,
            "|",
            Environment.GetEnvironmentVariable(SeasonDatabaseLogins.SeasonUserVariableName) ?? string.Empty,
            "|",
            Environment.GetEnvironmentVariable(SeasonDatabaseLogins.SeasonPasswordVariableName) ?? string.Empty,
            "|",
            Environment.GetEnvironmentVariable(DeveloperFolderPortPlanner.EnvironmentVariableName) ?? string.Empty);
    }

    private static void ApplyHostSettings(ConnectionSetting setting, HostSettings? hostSettings)
    {
        if (hostSettings is null || string.IsNullOrWhiteSpace(setting.ConnectionString))
        {
            return;
        }

        var portOffset = DeveloperFolderPortPlanner.ResolveRuntimePortOffset();
        if (portOffset == 0 && hostSettings.PortOffset > 0)
        {
            portOffset = hostSettings.PortOffset;
        }

        var builder = new NpgsqlConnectionStringBuilder(setting.ConnectionString)
        {
            Host = DatabaseConnectionStringHelper.DialedHost(hostSettings.DatabaseHost),
            Port = DeveloperFolderPortPlanner.ApplyOffset(hostSettings.DatabasePort, portOffset),
            Database = hostSettings.DatabaseName,
        };
        if (string.IsNullOrEmpty(builder.Username)
            || string.Equals(builder.Username, "postgres", StringComparison.OrdinalIgnoreCase))
        {
            builder.Username = hostSettings.DatabaseUser;
            builder.Password = hostSettings.DatabasePassword;
        }

        setting.ConnectionString = builder.ToString();
    }

    /// <summary>
    /// A Season 9 / Arena / Classic program (or opt-in split Season 6.3) uses its own database
    /// (<see cref="HnmoSeasonInstance.DatabaseNameFor(string, string, bool)"/>). The admin panel's
    /// users stay in the configured base database: one set of administrators across all seasons.
    /// </summary>
    /// <param name="setting">The connection setting to adjust.</param>
    /// <param name="contextType">The EF context type.</param>
    /// <param name="season">Optional explicit season override.</param>
    internal static void ApplySeason(ConnectionSetting setting, Type contextType, string? season = null)
    {
        var splitSeasonSix = HnmoSeasonInstance.IsSplitSeasonSixEnabled();
        var targetSeason = string.IsNullOrWhiteSpace(season) ? HnmoSeasonInstance.Current : HnmoSeasonInstance.Parse(season);
        if (!HnmoSeasonInstance.UsesSeparateSharedDatabase(targetSeason, splitSeasonSix)
            || string.IsNullOrWhiteSpace(setting.ConnectionString)
            || contextType.Name == "AdminPanelContext")
        {
            return;
        }

        setting.ConnectionString = SeasonConnectionString(
            targetSeason,
            setting.ConnectionString,
            splitSeasonSix);
    }

    /// <summary>The connection string of a season's database, built from the base database connection string.</summary>
    /// <param name="season">The season key.</param>
    /// <param name="connectionString">The base connection string.</param>
    /// <returns>The season's connection string.</returns>
    internal static string SeasonConnectionString(string season, string connectionString)
        => SeasonConnectionString(season, connectionString, splitSeasonSix: false);

    /// <summary>The connection string of a season's database, built from the base database connection string.</summary>
    /// <param name="season">The season key.</param>
    /// <param name="connectionString">The base connection string.</param>
    /// <param name="splitSeasonSix">When <see langword="true"/>, Season 6.3 maps to <c>{database}_s6</c>.</param>
    /// <returns>The season's connection string.</returns>
    internal static string SeasonConnectionString(string season, string connectionString, bool splitSeasonSix)
    {
        var builder = new NpgsqlConnectionStringBuilder(connectionString);
        var database = HnmoSeasonInstance.DatabaseNameFor(season, builder.Database ?? string.Empty, splitSeasonSix);
        if (database == builder.Database)
        {
            return connectionString;
        }

        builder.Database = database;
        return builder.ToString();
    }

    private IDictionary<Type, ConnectionSetting> LoadSettings(string baseDirectory, string settingsPath)
    {
        var settings = new XmlReaderSettings
        {
            IgnoreComments = true,
            IgnoreProcessingInstructions = true,
            IgnoreWhitespace = true,
            DtdProcessing = DtdProcessing.Ignore,
            CloseInput = true,
            XmlResolver = null,
        };
        var result = new Dictionary<Type, ConnectionSetting>();
        var configurationFilePath = Path.Combine(baseDirectory, this._fileName);
        var hostSettings = HostSettingsStore.TryLoad(settingsPath);
        // A file from an earlier HNMO folder names its settings with the earlier namespace: read it the same way.
        var text = System.Text.RegularExpressions.Regex.Replace(
            File.ReadAllText(configurationFilePath),
            "xmlns=\"https?://[^\"]+/ConnectionSettings\"",
            $"xmlns=\"{ConnectionSettings.XmlNamespace}\"");
        using var xmlReader = XmlReader.Create(new StringReader(text), settings);
        var serializer = new XmlSerializer(typeof(ConnectionSettings));
        if (serializer.CanDeserialize(xmlReader))
        {
            if (serializer.Deserialize(xmlReader) is ConnectionSettings xmlSettings)
            {
                foreach (var setting in xmlSettings.Connections)
                {
                    if (setting.ContextTypeName is null)
                    {
                        throw new InvalidDataException("ContextTypeName is null.");
                    }

                    if (setting.ConnectionString is null)
                    {
                        throw new InvalidDataException("ConnectionString is null.");
                    }

                    if (Type.GetType(setting.ContextTypeName, false, true) is { } contextType)
                    {
                        ApplyConfiguration(setting, contextType, hostSettings);
                        result.Add(contextType, setting);
                    }
                    else if (setting.ContextTypeName.EndsWith($".{nameof(TypedContext)}") || setting.ContextTypeName.EndsWith($".{nameof(TypedContext)}^1"))
                    {
                        ApplyConfiguration(setting, typeof(TypedContext), hostSettings);
                        result.Add(typeof(TypedContext), setting);
                    }
                    else
                    {
                        throw new InvalidDataException($"Unknown context type: {setting.ContextTypeName}");
                    }
                }
            }
        }

        return result;
    }

    internal static void ApplyConfiguration(ConnectionSetting setting, Type contextType, HostSettings? hostSettings, string? season = null)
    {
        var isAdminConnection = !string.IsNullOrWhiteSpace(setting.ConnectionString)
            && new NpgsqlConnectionStringBuilder(setting.ConnectionString).Username is var rawUser
            && (string.IsNullOrEmpty(rawUser) || string.Equals(rawUser, "postgres", StringComparison.OrdinalIgnoreCase));
        ApplyHostSettings(setting, hostSettings);
        DatabaseConnectionStringHelper.ApplyEnvironmentVariables(setting, overrideAdminCredentials: isAdminConnection);
        ApplySeason(setting, contextType, season);
    }
}
