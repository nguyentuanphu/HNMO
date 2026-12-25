// <copyright file="JsonQueryBuilder.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Json;

using System.Collections.Generic;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

/// <summary>Builds the query which gets objects with everything that belongs to them as JSON (section 3.1 of the persistence-ef spec).</summary>
/// <remarks>
/// The first two columns are the identifier, the third one is the JSON. A table between two others is named after the list of the objects,
/// without <c>Joined</c>, because the reader of the JSON looks for this name.
/// </remarks>
public class JsonQueryBuilder
{
    private const char FirstAlias = 'a';
    private const char LastAlias = 'h';
    private const string JoinedPrefix = "Joined";

    /// <summary>Builds the query for a type.</summary>
    /// <param name="type">The type. Its model decides which references are part of the JSON.</param>
    /// <param name="byId">If set to <c>true</c>, the query has the parameter <c>@id</c> and gives only this object.</param>
    /// <returns>The query.</returns>
    public virtual string BuildJsonQueryForEntity(IEntityType type, bool byId)
    {
        var builder = new StringBuilder("select result.\"Id\" as \"$id\", result.\"Id\" as id, row_to_json(result) as ").Append(Quote(type.GetTableName()!)).Append(" from (");
        this.AppendRows(builder, type, FirstAlias, null);
        return builder.Append(byId ? ") result where result.\"Id\" = @id;" : ") result;").ToString();
    }

    /// <summary>Gets the references and lists of a type in the order in which they are read.</summary>
    /// <param name="type">The type.</param>
    /// <returns>The references and lists.</returns>
    public virtual IEnumerable<INavigation> GetNavigations(IEntityType type) => type.GetNavigations().OrderBy(x => x.Name, StringComparer.Ordinal);

    private static string Quote(string name) => $"\"{name.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";

    private static string GetTable(IEntityType type) => $"{Quote(type.GetSchema() ?? "public")}.{Quote(type.GetTableName()!)}";

    private static string GetColumn(char alias, IForeignKey key) => $"{alias}.{Quote(key.Properties[0].GetColumnName())}";

    private void AppendRows(StringBuilder builder, IEntityType type, char alias, string? condition)
    {
        builder.Append("select ").Append(alias).Append(".\"Id\" as \"$id\", ").Append(alias).Append(".*");
        foreach (var navigation in this.GetNavigations(type))
        {
            this.AppendNavigation(builder, navigation, alias);
        }

        builder.Append(" from ").Append(GetTable(type)).Append(' ').Append(alias);
        if (condition is not null)
        {
            builder.Append(" where ").Append(condition);
        }
    }

    private void AppendNavigation(StringBuilder builder, INavigation navigation, char alias)
    {
        var key = navigation.ForeignKey;
        var target = navigation.TargetEntityType;
        var isPart = AggregateParts.IsPart(navigation);
        var name = navigation.Name;
        if (navigation is { IsCollection: false, IsOnDependent: true } && !isPart)
        {
            var column = GetColumn(alias, key);
            var reference = $"json_build_object('$ref', {column})";
            builder.Append(", ").Append(navigation.Inverse is { } inverse && AggregateParts.IsPart(inverse) ? reference : $"(case when {column} is null then null else {reference} end)")
                .Append(" as ").Append(Quote(name));
            return;
        }

        if (alias == LastAlias)
        {
            return;
        }

        var next = (char)(alias + 1);
        var condition = navigation.IsOnDependent ? $"{next}.\"Id\" = {GetColumn(alias, key)}" : $"{GetColumn(next, key)} = {alias}.\"Id\"";
        if (navigation.IsCollection)
        {
            builder.Append(", array_to_json(array(");
            if (name.StartsWith(JoinedPrefix, StringComparison.Ordinal))
            {
                var targetKey = target.GetForeignKeys().Single(x => x != key);
                builder.Append($"select json_build_object('$ref', {GetColumn(next, targetKey)}) from {GetTable(target)} {next} where {condition}");
                name = name[JoinedPrefix.Length..];
            }
            else if (isPart)
            {
                this.AppendObjects(builder, target, next, condition);
            }
            else
            {
                builder.Append($"select json_build_object('$ref', {next}.\"Id\") from {GetTable(target)} {next} where {condition}");
            }

            builder.Append("))");
        }
        else
        {
            builder.Append(", (");
            if (isPart)
            {
                this.AppendObjects(builder, target, next, condition);
            }
            else
            {
                builder.Append($"select json_build_object('$ref', {next}.\"Id\") from {GetTable(target)} {next} where {condition}");
            }

            builder.Append(')');
        }

        builder.Append(" as ").Append(Quote(name));
    }

    private void AppendObjects(StringBuilder builder, IEntityType type, char alias, string condition)
    {
        builder.Append("select row_to_json(").Append(alias).Append(") from (");
        this.AppendRows(builder, type, alias, condition);
        builder.Append(") ").Append(alias);
    }
}
