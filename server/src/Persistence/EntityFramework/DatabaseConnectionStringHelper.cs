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
/// When variables are unset or empty, existing values remain unchanged.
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

        if (TryParseSslMode(sslModeRaw, out var sslMode))
        {
            builder.SslMode = sslMode;
            changed = true;
        }

        if (!string.IsNullOrWhiteSpace(rootCertificate))
        {
            builder.RootCertificate = rootCertificate.Trim();
            changed = true;
        }

        return changed ? builder.ToString() : connectionString;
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
