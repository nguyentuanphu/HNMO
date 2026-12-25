// <copyright file="TestConnections.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Tests;

using System.Threading;
using HNMO.Persistence.EntityFramework.AdminAuth;
using Npgsql;

/// <summary>Each role has a login of its own, as on a server.</summary>
/// <param name="owner">The connection string of the owner.</param>
/// <param name="suffix">Makes the names of the logins unique.</param>
internal sealed class TestConnections(string owner, string suffix) : IDatabaseConnectionSettingProvider
{
    /// <summary>Gets the name of the database which all realms share.</summary>
    public string SharedName { get; } = new NpgsqlConnectionStringBuilder(owner).Database!;

    /// <inheritdoc />
    public string RealmSuffix { get; set; } = string.Empty;

    /// <summary>Gets the connection string of the owner.</summary>
    /// <param name="database">The database. Without it, the one of the realm.</param>
    /// <returns>The connection string.</returns>
    public string GetOwner(string? database = null) => new NpgsqlConnectionStringBuilder(owner) { Database = database ?? this.SharedName + this.RealmSuffix }.ConnectionString;

    /// <inheritdoc />
    public Task InitializeAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    /// <inheritdoc />
    public ConnectionSetting GetConnectionSetting(Type contextType) => new()
    {
        ContextTypeName = contextType.FullName,
        DatabaseEngine = DatabaseEngine.Npgsql,
        ConnectionString = contextType == typeof(AdminPanelContext) ? this.GetOwner(this.SharedName)
            : contextType == typeof(AccountContext) || contextType == typeof(TradeContext) ? this.GetLogin("account")
            : contextType == typeof(ConfigurationContext) ? this.GetLogin("config")
            : contextType == typeof(GuildContext) ? this.GetLogin("guild")
            : contextType == typeof(FriendContext) ? this.GetLogin("friend")
            : this.GetOwner(),
    };

    private string GetLogin(string role) => new NpgsqlConnectionStringBuilder(this.GetOwner()) { Username = $"{role}_{suffix}", Password = suffix }.ConnectionString;
}
