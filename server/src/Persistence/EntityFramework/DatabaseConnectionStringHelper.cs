// <copyright file="DatabaseConnectionStringHelper.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.Text.RegularExpressions;

/// <summary>
/// Shared helper to apply the <c>DB_HOST</c>, <c>DB_ADMIN_USER</c> and <c>DB_ADMIN_PW</c>
/// environment variables to a connection string.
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
    {
        if (setting.ConnectionString is null)
        {
            return;
        }

        setting.ConnectionString = ApplyEnvironmentVariables(setting.ConnectionString);
    }

    /// <summary>
    /// Applies the environment variables to the specified connection string.
    /// </summary>
    /// <param name="connectionString">The connection string.</param>
    /// <returns>The adjusted connection string.</returns>
    public static string ApplyEnvironmentVariables(string connectionString)
    {
        if (Environment.GetEnvironmentVariable(DbHostVariableName) is { } dbHost
            && !string.IsNullOrEmpty(dbHost))
        {
            connectionString = ServerRegex().Replace(connectionString, $"Server={dbHost};");
        }

        if (connectionString.Contains("User Id=postgres;", StringComparison.Ordinal))
        {
            if (Environment.GetEnvironmentVariable(DbAdminUserVariableName) is { } dbAdminUser
                && !string.IsNullOrEmpty(dbAdminUser))
            {
                connectionString = connectionString.Replace("User Id=postgres;", $"User Id={dbAdminUser};", StringComparison.Ordinal);
            }

            if (Environment.GetEnvironmentVariable(DbAdminPasswordVariableName) is { } dbAdminPassword
                && !string.IsNullOrEmpty(dbAdminPassword))
            {
                connectionString = connectionString.Replace("Password=admin;", $"Password={dbAdminPassword};", StringComparison.Ordinal);
            }
        }

        return connectionString;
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

    [GeneratedRegex("Server=[^;]+;")]
    private static partial Regex ServerRegex();
}
