// <copyright file="MyNpgsqlMigrationsSqlGenerator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using HNMO.Persistence.EntityFramework.Model;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure.Internal;
using Npgsql.EntityFrameworkCore.PostgreSQL.Migrations;

/// <summary>Creates the login of a role together with its schema, and gives the roles the rights which they need (section 2.4 of the persistence-ef spec).</summary>
/// <param name="dependencies">The services.</param>
/// <param name="npgsqlOptions">The options of the provider.</param>
/// <remarks>A login belongs to the whole server, so that the databases of the other realms find it there already.</remarks>
#pragma warning disable EF1001 // The base class needs the options of the provider.
public class MyNpgsqlMigrationsSqlGenerator(MigrationsSqlGeneratorDependencies dependencies, INpgsqlSingletonOptions npgsqlOptions) : NpgsqlMigrationsSqlGenerator(dependencies, npgsqlOptions)
#pragma warning restore EF1001
{
    private const string DataSchema = "data";

    /// <inheritdoc />
    protected override void Generate(EnsureSchemaOperation operation, IModel? model, MigrationCommandListBuilder builder)
    {
        base.Generate(operation, model, builder);
        if (GetOwner(operation.Name) is not { } role)
        {
            return;
        }

        var schema = this.Quote(operation.Name);
        var name = ConnectionConfigurator.GetRoleName(role) ?? throw new InvalidOperationException($"The role {role} has no login.");
        var login = this.Quote(name);
        var password = ConnectionConfigurator.GetRolePassword(role) is { Length: > 0 } value ? $" PASSWORD {GetLiteral(value)}" : string.Empty;
        this.Add(builder, GetBlock($"BEGIN IF NOT EXISTS (SELECT FROM pg_catalog.pg_roles WHERE rolname = {GetLiteral(name)}) THEN CREATE ROLE {login} LOGIN{password}; END IF; END"));
        this.Add(builder, $"GRANT SELECT, UPDATE, INSERT, DELETE ON ALL TABLES IN SCHEMA {schema} TO {login};");
        this.Add(builder, $"ALTER DEFAULT PRIVILEGES IN SCHEMA {schema} GRANT ALL ON TABLES TO {login};");
        this.Add(builder, $"GRANT USAGE ON SCHEMA {schema} TO {login};");
    }

    /// <inheritdoc />
    protected override void Generate(CreateTableOperation operation, IModel? model, MigrationCommandListBuilder builder, bool terminate = true)
    {
        base.Generate(operation, model, builder, terminate);
        if (operation.Schema != DataSchema || !terminate)
        {
            return;
        }

        foreach (var role in GetReaders(operation.Name))
        {
            var login = this.Quote(ConnectionConfigurator.GetRoleName(role) ?? throw new InvalidOperationException($"The role {role} has no login."));
            this.Add(builder, $"GRANT SELECT ON TABLE {this.Dependencies.SqlGenerationHelper.DelimitIdentifier(operation.Name, operation.Schema)} TO {login};");
            this.Add(builder, $"GRANT USAGE ON SCHEMA {this.Quote(DataSchema)} TO {login};");
        }
    }

    private static DatabaseRole? GetOwner(string schema) => schema switch
    {
        DataSchema => DatabaseRole.Account,
        "config" => DatabaseRole.Configuration,
        "guild" => DatabaseRole.Guild,
        "friend" => DatabaseRole.Friend,
        _ => null,
    };

    private static DatabaseRole[] GetReaders(string table) => table switch
    {
        nameof(Item) or nameof(ItemOptionLink) or nameof(ItemItemOfItemSet) or nameof(ItemStorage) => [DatabaseRole.Configuration],
        nameof(Character) => [DatabaseRole.Guild, DatabaseRole.Friend],
        _ => [],
    };

    /// <summary>Writes a text so that it's the same with each setting of the server.</summary>
    private static string GetLiteral(string value)
        => value.Contains('\\', StringComparison.Ordinal) ? $"E'{value.Replace(@"\", @"\\", StringComparison.Ordinal).Replace("'", "''", StringComparison.Ordinal)}'" : $"'{value.Replace("'", "''", StringComparison.Ordinal)}'";

    /// <summary>Makes a block whose end can't be a part of its text.</summary>
    private static string GetBlock(string text)
    {
        var tag = "$hnmo$";
        for (var number = 1; text.Contains(tag, StringComparison.Ordinal); number++)
        {
            tag = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"$hnmo{number}$");
        }

        return $"DO {tag} {text} {tag};";
    }

    private string Quote(string name) => this.Dependencies.SqlGenerationHelper.DelimitIdentifier(name);

    private void Add(MigrationCommandListBuilder builder, string command)
    {
        builder.AppendLine(command);
        this.EndStatement(builder);
    }
}
