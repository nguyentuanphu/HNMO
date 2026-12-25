// <copyright file="ConfigFileDatabaseConnectionStringProvider.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using System.Xml;
using System.Xml.Serialization;
using HNMO.Interfaces;
using HNMO.Persistence.EntityFramework.AdminAuth;
using Npgsql;

/// <summary>Reads the connections from the file ConnectionSettings.xml.</summary>
/// <param name="getHostSettings">Gets what the host has set, if there is something.</param>
/// <param name="season">The realm. Without one it's the realm of the process.</param>
/// <param name="path">The path of the file. Without one it's the file beside the program.</param>
public partial class ConfigFileDatabaseConnectionStringProvider(Func<HostSettings?>? getHostSettings = null, string? season = null, string? path = null) : IDatabaseConnectionSettingProvider
{
    private const string FileName = "ConnectionSettings.xml";
    private const string DefaultOwner = "postgres";

    /// <summary>Older files have the typed context with the mark of a generic type.</summary>
    private const string LegacyTypedContextName = ".TypedContext^1";

    private static readonly IReadOnlyDictionary<string, Type> ContextTypes = new[]
    {
        typeof(EntityDataContext), typeof(ConfigurationContext), typeof(AccountContext), typeof(TradeContext),
        typeof(GuildContext), typeof(FriendContext), typeof(TypedContext), typeof(AdminPanelContext),
    }.ToDictionary(x => x.FullName!);

    private IReadOnlyDictionary<Type, ConnectionSetting>? _settings;

    /// <inheritdoc />
    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        var text = await File.ReadAllTextAsync(FindFile(path), cancellationToken).ConfigureAwait(false);
        var hostSettings = getHostSettings?.Invoke();
        var settings = new Dictionary<Type, ConnectionSetting>();
        foreach (var setting in Parse(text).Connections)
        {
            if (FindContextType(setting.ContextTypeName) is not { } contextType)
            {
                continue;
            }

            setting.ConnectionString = this.Complete(contextType, setting.ConnectionString ?? string.Empty, hostSettings);
            settings[contextType] = setting;
        }

        this._settings = settings;
    }

    /// <inheritdoc />
    public ConnectionSetting GetConnectionSetting(Type contextType)
    {
        var settings = this._settings ?? throw new InvalidOperationException("The connections aren't loaded yet.");
        return settings.GetValueOrDefault(contextType) ?? throw new InvalidOperationException($"There is no connection for {contextType.Name}.");
    }

    private static string FindFile(string? path)
    {
        if (path is not null)
        {
            return path;
        }

        // A program in a single file has no folder of its assembly.
        var folder = Path.GetDirectoryName(typeof(ConfigFileDatabaseConnectionStringProvider).Assembly.Location);
        var file = string.IsNullOrEmpty(folder) ? null : Path.Combine(folder, FileName);
        return File.Exists(file) ? file : Path.Combine(AppContext.BaseDirectory, FileName);
    }

    private static ConnectionSettings Parse(string text)
    {
        using var reader = XmlReader.Create(new StringReader(OtherNamespace().Replace(text, $"xmlns=\"{ConnectionSettings.XmlNamespace}\"")));
        return (ConnectionSettings)new XmlSerializer(typeof(ConnectionSettings)).Deserialize(reader)!;
    }

    private static Type? FindContextType(string? name)
    {
        var fullName = name?.Split(',')[0].Trim() ?? string.Empty;
        return fullName.EndsWith(LegacyTypedContextName, StringComparison.Ordinal) ? typeof(TypedContext) : ContextTypes.GetValueOrDefault(fullName);
    }

    private static string ApplyHostSettings(string connectionString, HostSettings settings)
    {
        var builder = new NpgsqlConnectionStringBuilder(connectionString);
        builder.Host = settings.DatabaseHost is { Length: > 0 } host ? host : builder.Host;
        builder.Port = settings.DatabasePort ?? builder.Port;
        builder.Database = settings.DatabaseName is { Length: > 0 } name ? name : builder.Database;

        // The other logins have only the rights of their role, so that they stay as they are.
        if (string.IsNullOrEmpty(builder.Username) || builder.Username == DefaultOwner)
        {
            builder.Username = settings.DatabaseUser is { Length: > 0 } user ? user : builder.Username;
            builder.Password = settings.DatabasePassword is { Length: > 0 } password ? password : builder.Password;
        }

        return builder.ConnectionString;
    }

    [GeneratedRegex("xmlns=\"https?://[^\"]+/ConnectionSettings\"")]
    private static partial Regex OtherNamespace();

    /// <remarks>As before, the environment variables have no effect when the host has set something.</remarks>
    private string Complete(Type contextType, string connectionString, HostSettings? hostSettings)
    {
        var result = hostSettings is null ? DatabaseConnectionStringHelper.ApplyEnvironmentVariables(connectionString) : ApplyHostSettings(connectionString, hostSettings);
        var realm = season ?? HnmoSeasonInstance.Current;

        // There is only one administration for all realms.
        if (contextType == typeof(AdminPanelContext) || HnmoSeasonInstance.IsPrimary(realm))
        {
            return result;
        }

        var builder = new NpgsqlConnectionStringBuilder(result);
        builder.Database = HnmoSeasonInstance.DatabaseNameFor(realm, builder.Database ?? string.Empty);
        return builder.ConnectionString;
    }
}
