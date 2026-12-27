// <copyright file="DatabaseConnectionStringHelper.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using HNMO.Interfaces;
using Npgsql;

/// <summary>
/// Shared helper to apply the <c>DB_HOST</c>, <c>DB_ADMIN_USER</c> and <c>DB_ADMIN_PW</c>
/// environment variables to a connection string, as well as scoped per-season credentials
/// (<c>DB_SEASON_USER</c> and <c>DB_SEASON_PW</c>) when supplied by the launcher.
/// When the variables are not set (or empty), the connection string is left unchanged,
/// so the default password <c>admin</c> keeps working and existing databases are unaffected.
/// </summary>
public static partial class DatabaseConnectionStringHelper
{
    /// <summary>
    /// Gets the environment variable name for the database host.
    /// </summary>
    public static string DbHostVariableName { get; } = "DB_HOST";

    /// <summary>
    /// Gets the environment variable name for the admin user.
    /// </summary>
    public static string DbAdminUserVariableName { get; } = "DB_ADMIN_USER";

    /// <summary>
    /// Gets the environment variable name for the admin password.
    /// </summary>
    public static string DbAdminPasswordVariableName { get; } = "DB_ADMIN_PW";

    /// <summary>
    /// Applies the environment variables to the connection string of the specified setting, in place.
    /// </summary>
    /// <param name="setting">The setting to adjust.</param>
    public static void ApplyEnvironmentVariables(ConnectionSetting setting)
        => ApplyEnvironmentVariables(setting, overrideAdminCredentials: false);

    /// <summary>
    /// Applies the environment variables to the specified connection string.
    /// </summary>
    /// <param name="connectionString">The connection string.</param>
    /// <returns>The adjusted connection string.</returns>
    public static string ApplyEnvironmentVariables(string connectionString)
        => ApplyEnvironmentVariables(connectionString, overrideAdminCredentials: false);

    internal static void ApplyEnvironmentVariables(ConnectionSetting setting, bool overrideAdminCredentials)
    {
        if (setting.ConnectionString is null)
        {
            return;
        }

        setting.ConnectionString = ApplyEnvironmentVariables(setting.ConnectionString, overrideAdminCredentials);
    }

    internal static string ApplyEnvironmentVariables(string connectionString, bool overrideAdminCredentials)
    {
        ArgumentNullException.ThrowIfNull(connectionString);

        var dbHost = Environment.GetEnvironmentVariable(DbHostVariableName);
        var dbAdminUser = Environment.GetEnvironmentVariable(DbAdminUserVariableName);
        var dbAdminPassword = Environment.GetEnvironmentVariable(DbAdminPasswordVariableName);
        var seasonUser = Environment.GetEnvironmentVariable(SeasonDatabaseLogins.SeasonUserVariableName);
        var seasonPassword = Environment.GetEnvironmentVariable(SeasonDatabaseLogins.SeasonPasswordVariableName);
        var hasSeasonOverride = !string.IsNullOrWhiteSpace(seasonUser) && !string.IsNullOrEmpty(seasonPassword);
        if (string.IsNullOrEmpty(dbHost)
            && string.IsNullOrEmpty(dbAdminUser)
            && string.IsNullOrEmpty(dbAdminPassword)
            && !hasSeasonOverride)
        {
            return connectionString;
        }

        var builder = new NpgsqlConnectionStringBuilder(connectionString);
        var changed = false;

        if (!string.IsNullOrEmpty(dbHost) && !string.IsNullOrEmpty(builder.Host))
        {
            builder.Host = dbHost;
            changed = true;
        }

        if (hasSeasonOverride && (overrideAdminCredentials || string.Equals(builder.Username, "postgres", StringComparison.OrdinalIgnoreCase)))
        {
            builder.Username = seasonUser!.Trim();
            builder.Password = seasonPassword;
            return builder.ToString();
        }

        if (overrideAdminCredentials || string.Equals(builder.Username, "postgres", StringComparison.OrdinalIgnoreCase))
        {
            if (!string.IsNullOrEmpty(dbAdminUser))
            {
                builder.Username = dbAdminUser;
                changed = true;
            }

            if (!string.IsNullOrEmpty(dbAdminPassword)
                && (overrideAdminCredentials || string.Equals(builder.Password, "admin", StringComparison.Ordinal)))
            {
                builder.Password = dbAdminPassword;
                changed = true;
            }
        }

        return changed ? builder.ToString() : connectionString;
    }

    /// <summary>
    /// Gets the address the server dials for a configured database host. "localhost" becomes 127.0.0.1: Windows tries ::1
    /// first, and the packaged database listens on 127.0.0.1 only, so every new connection waited two seconds for the refusal.
    /// </summary>
    /// <param name="configuredHost">The host of the settings.</param>
    /// <returns>The host to dial.</returns>
    public static string DialedHost(string? configuredHost)
    {
        var host = configuredHost?.Trim() ?? string.Empty;
        return host.Length == 0 || host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ? "127.0.0.1" : host;
    }
}
