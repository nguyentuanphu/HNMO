// <copyright file="DatabaseConnectionStringHelper.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.Globalization;
using Npgsql;

/// <summary>
/// Shared helper to apply PostgreSQL connection environment variables (<c>DB_HOST</c>, <c>DB_PORT</c>, <c>DB_NAME</c>,
/// <c>DB_ADMIN_USER</c>, <c>DB_ADMIN_PW</c>, <c>DB_SSL_MODE</c>/<c>PGSSLMODE</c>, and <c>DB_SSL_ROOT_CERT</c>/<c>PGSSLROOTCERT</c>)
/// to a connection string using <see cref="NpgsqlConnectionStringBuilder"/>.
/// Environment-only external DB deployments may also set <c>HNMO_SHARED_DB_NAME</c>, <c>HNMO_HA_LEASE=1</c>,
/// and <c>HNMO_DATA_PROTECTION_DB=1</c> without persisting credentials to <c>hnmo-settings.json</c>.
/// When connecting to a non-loopback host without an explicit SSL mode, TLS defaults to <see cref="SslMode.Require"/>
/// unless <c>Disable</c> or another mode is explicitly configured.
/// </summary>
public static class DatabaseConnectionStringHelper
{
    /// <summary>Gets the environment variable name for the database host.</summary>
    public static string DbHostVariableName { get; } = "DB_HOST";

    /// <summary>Gets the environment variable name for the database port.</summary>
    public static string DbPortVariableName { get; } = "DB_PORT";

    /// <summary>Gets the environment variable name for the database name.</summary>
    public static string DbNameVariableName { get; } = "DB_NAME";

    /// <summary>Gets the environment variable name for the admin user.</summary>
    public static string DbAdminUserVariableName { get; } = "DB_ADMIN_USER";

    /// <summary>Gets the environment variable name for the admin password.</summary>
    public static string DbAdminPasswordVariableName { get; } = "DB_ADMIN_PW";

    /// <summary>Gets the environment variable name for the PostgreSQL SSL mode.</summary>
    public static string DbSslModeVariableName { get; } = "DB_SSL_MODE";

    /// <summary>Gets the standard libpq environment variable name for the PostgreSQL SSL mode.</summary>
    public static string PgSslModeVariableName { get; } = "PGSSLMODE";

    /// <summary>Gets the environment variable name for the PostgreSQL SSL root certificate path.</summary>
    public static string DbSslRootCertVariableName { get; } = "DB_SSL_ROOT_CERT";

    /// <summary>Gets the standard libpq environment variable name for the PostgreSQL SSL root certificate path.</summary>
    public static string PgSslRootCertVariableName { get; } = "PGSSLROOTCERT";

    /// <summary>Gets the environment variable name overriding the shared host database name.</summary>
    public static string SharedDbNameVariableName { get; } = "HNMO_SHARED_DB_NAME";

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
    /// Applies the current process environment variables to the specified connection string.
    /// </summary>
    /// <param name="connectionString">The connection string.</param>
    /// <returns>The adjusted connection string.</returns>
    public static string ApplyEnvironmentVariables(string connectionString)
        => ApplyOverrides(
            connectionString,
            host: Environment.GetEnvironmentVariable(DbHostVariableName),
            portRaw: Environment.GetEnvironmentVariable(DbPortVariableName),
            database: Environment.GetEnvironmentVariable(DbNameVariableName),
            username: Environment.GetEnvironmentVariable(DbAdminUserVariableName),
            password: Environment.GetEnvironmentVariable(DbAdminPasswordVariableName),
            sslModeRaw: Environment.GetEnvironmentVariable(DbSslModeVariableName) ?? Environment.GetEnvironmentVariable(PgSslModeVariableName),
            rootCertificate: Environment.GetEnvironmentVariable(DbSslRootCertVariableName) ?? Environment.GetEnvironmentVariable(PgSslRootCertVariableName));

    /// <summary>
    /// Applies explicit PostgreSQL connection overrides via <see cref="NpgsqlConnectionStringBuilder"/>.
    /// Null or whitespace values leave the corresponding property unchanged.
    /// </summary>
    /// <param name="connectionString">The base connection string.</param>
    /// <param name="host">Optional host override.</param>
    /// <param name="portRaw">Optional port override string (1–65535).</param>
    /// <param name="database">Optional database name override.</param>
    /// <param name="username">Optional username override.</param>
    /// <param name="password">Optional password override.</param>
    /// <param name="sslModeRaw">Optional SSL mode override (<c>Disable</c>, <c>Allow</c>, <c>Prefer</c>, <c>Require</c>, <c>VerifyCA</c>, <c>VerifyFull</c>).</param>
    /// <param name="rootCertificate">Optional root CA certificate path override.</param>
    /// <returns>The updated connection string.</returns>
    public static string ApplyOverrides(
        string connectionString,
        string? host = null,
        string? portRaw = null,
        string? database = null,
        string? username = null,
        string? password = null,
        string? sslModeRaw = null,
        string? rootCertificate = null)
    {
        var builder = new NpgsqlConnectionStringBuilder(connectionString);
        var changed = false;

        if (!string.IsNullOrWhiteSpace(host))
        {
            builder.Host = host.Trim();
            changed = true;
        }

        if (!string.IsNullOrWhiteSpace(portRaw)
            && int.TryParse(portRaw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var port)
            && port is >= 1 and <= 65535)
        {
            builder.Port = port;
            changed = true;
        }

        if (!string.IsNullOrWhiteSpace(database))
        {
            builder.Database = database.Trim();
            changed = true;
        }

        if (!string.IsNullOrWhiteSpace(username))
        {
            builder.Username = username.Trim();
            changed = true;
        }

        if (!string.IsNullOrEmpty(password))
        {
            builder.Password = password;
            changed = true;
        }

        var hasExplicitSslMode = HasExplicitSslMode(connectionString);
        if (TryParseSslMode(sslModeRaw, out var sslMode))
        {
            builder.SslMode = sslMode;
            hasExplicitSslMode = true;
            changed = true;
        }
        else if (!hasExplicitSslMode && IsNonLoopbackHost(builder.Host))
        {
            // Default remote/external PostgreSQL connections to Require TLS unless explicitly overridden (e.g. Disable).
            builder.SslMode = SslMode.Require;
            changed = true;
        }

        if (!string.IsNullOrWhiteSpace(rootCertificate))
        {
            builder.RootCertificate = rootCertificate.Trim();
            changed = true;
        }

        return changed ? builder.ToString() : connectionString;
    }

    /// <summary>Returns <see langword="true"/> when <paramref name="connectionString"/> explicitly specifies an SSL Mode keyword.</summary>
    /// <param name="connectionString">The raw connection string.</param>
    /// <returns><see langword="true"/> when <c>SSL Mode</c>/<c>SslMode</c> is present.</returns>
    internal static bool HasExplicitSslMode(string connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return false;
        }

        // Use DbConnectionStringBuilder (not NpgsqlConnectionStringBuilder) so we detect only keys
        // explicitly present in the raw connection string rather than Npgsql's pre-populated defaults.
        var raw = new System.Data.Common.DbConnectionStringBuilder
        {
            ConnectionString = connectionString,
        };
        return raw.ContainsKey("SSL Mode") || raw.ContainsKey("SslMode") || raw.ContainsKey("sslmode");
    }

    /// <summary>Returns <see langword="true"/> when <paramref name="host"/> is non-empty and not a loopback host (<c>localhost</c>, <c>127.0.0.1</c>, <c>::1</c>).</summary>
    /// <param name="host">The PostgreSQL host name or address.</param>
    /// <returns><see langword="true"/> for remote hosts.</returns>
    internal static bool IsNonLoopbackHost(string? host)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            return false;
        }

        // Handle comma-separated multi-host connection strings: treat as remote if any host is non-loopback.
        foreach (var entry in host.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var normalized = entry.Trim('[', ']').TrimEnd('.');
            if (string.IsNullOrWhiteSpace(normalized))
            {
                continue;
            }

            if (string.Equals(normalized, "localhost", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (System.Net.IPAddress.TryParse(normalized, out var ip))
            {
                if (ip.IsIPv4MappedToIPv6)
                {
                    ip = ip.MapToIPv4();
                }

                if (System.Net.IPAddress.IsLoopback(ip))
                {
                    continue;
                }
            }

            return true;
        }

        return false;
    }

    /// <summary>Parses a PostgreSQL SSL mode string into an <see cref="SslMode"/> value.</summary>
    /// <param name="raw">The raw SSL mode string.</param>
    /// <param name="sslMode">The parsed mode when successful.</param>
    /// <returns><c>true</c> if parsed cleanly; otherwise <c>false</c>.</returns>
    public static bool TryParseSslMode(string? raw, out SslMode sslMode)
    {
        sslMode = SslMode.Prefer;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        return raw.Trim().ToLowerInvariant() switch
        {
            "disable" => Set(SslMode.Disable, out sslMode),
            "allow" => Set(SslMode.Allow, out sslMode),
            "prefer" => Set(SslMode.Prefer, out sslMode),
            "require" => Set(SslMode.Require, out sslMode),
            "verifyca" or "verify-ca" => Set(SslMode.VerifyCA, out sslMode),
            "verifyfull" or "verify-full" => Set(SslMode.VerifyFull, out sslMode),
            _ => false,
        };

        static bool Set(SslMode value, out SslMode target)
        {
            target = value;
            return true;
        }
    }
}
