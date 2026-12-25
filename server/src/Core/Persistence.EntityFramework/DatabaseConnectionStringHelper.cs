// <copyright file="DatabaseConnectionStringHelper.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using Npgsql;

/// <summary>Changes connection strings with environment variables.</summary>
public static class DatabaseConnectionStringHelper
{
    private const string DefaultAdminUser = "postgres";
    private const string DefaultAdminPassword = "admin";

    /// <summary>Gets the name of the variable with the address of the server.</summary>
    public static string DbHostVariableName => "DB_HOST";

    /// <summary>Gets the name of the variable with the name of the owner.</summary>
    public static string DbAdminUserVariableName => "DB_ADMIN_USER";

    /// <summary>Gets the name of the variable with the password of the owner.</summary>
    public static string DbAdminPasswordVariableName => "DB_ADMIN_PW";

    /// <summary>Applies the variables which are set. The name and the password only replace the default ones.</summary>
    /// <param name="connectionString">The connection string.</param>
    /// <returns>The connection string.</returns>
    public static string ApplyEnvironmentVariables(string connectionString)
    {
        var host = Read(DbHostVariableName);
        var user = Read(DbAdminUserVariableName);
        var password = Read(DbAdminPasswordVariableName);
        if ((host ?? user ?? password) is null)
        {
            return connectionString;
        }

        var builder = new NpgsqlConnectionStringBuilder(connectionString);
        builder.Host = host ?? builder.Host;
        builder.Username = builder.Username == DefaultAdminUser ? user ?? builder.Username : builder.Username;
        builder.Password = builder.Password == DefaultAdminPassword ? password ?? builder.Password : builder.Password;
        return builder.ConnectionString;
    }

    private static string? Read(string variable) => Environment.GetEnvironmentVariable(variable) is { Length: > 0 } value ? value : null;
}
