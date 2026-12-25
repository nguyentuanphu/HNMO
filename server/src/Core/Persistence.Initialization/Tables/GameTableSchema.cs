// <copyright file="GameTableSchema.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tables;

using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using HNMO.AttributeSystem;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Composition;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.Interfaces;

/// <summary>Knows which tables there are. They follow from the data model, so that nothing of it can be forgotten.</summary>
/// <remarks>
/// Each class has a file with the names of its columns and its rows: <c>{ "columns": ["Id", "Number"], "rows": [["0000…", 1]] }</c>.
/// What only points back to the owner is left out, because the owner has the list already.
/// The settings of the plug-ins and the global settings aren't in the tables, because this project has them.
/// </remarks>
internal static class GameTableSchema
{
    private static readonly Dictionary<Type, string> OwnerNames = new()
    {
        [typeof(ExitGate)] = nameof(ExitGate.Map),
        [typeof(MonsterSpawnArea)] = nameof(MonsterSpawnArea.GameMap),
        [typeof(ItemOfItemSet)] = nameof(ItemOfItemSet.ItemSetGroup),
    };

    /// <summary>What the data model calls a part, although the list of the configuration has it, too. So it's only a reference here.</summary>
    private static readonly HashSet<(Type, string)> SharedParts = [(typeof(Buff), nameof(Buff.MagicEffectDefinition))];

    /// <summary>What the data model requires, but the game can be without: some options have their effects only in their levels.</summary>
    private static readonly HashSet<(Type, string)> OptionalNames = [(typeof(IncreasableItemOption), nameof(IncreasableItemOption.PowerUpDefinition))];

    /// <summary>What belongs to a person isn't in the tables.</summary>
    private static readonly HashSet<string> PrivateNames =
        [nameof(Account.PasswordHash), nameof(Account.SecurityCode), nameof(Account.VaultPassword), nameof(Account.EMail), nameof(Character.Letters)];

    /// <summary>Gets the tables. The first one has the configuration of the game itself.</summary>
    public static IReadOnlyList<GameTable> Tables { get; } = CreateTables(typeof(GameConfiguration), _ => true);

    /// <summary>Gets the tables of accounts for tests. The first one has the accounts. They point to rows of <see cref="Tables"/>, too.</summary>
    public static IReadOnlyList<GameTable> AccountTables { get; } = CreateTables(typeof(Account), x => x.IsPart);

    /// <summary>Gets how the values are written.</summary>
    public static JsonSerializerOptions ValueOptions { get; } = new()
    {
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter(), new LocalizedStringJsonConverter() },
    };

    /// <summary>Gets the property which points back to the owner.</summary>
    /// <param name="type">The class.</param>
    /// <returns>The property; <c>null</c> if the objects don't know their owner.</returns>
    public static PropertyInfo? GetOwnerProperty(Type type) => OwnerNames.TryGetValue(type, out var name) ? type.GetProperty(name) : null;

    private static List<GameTable> CreateTables(Type root, Func<GameTableColumn, bool> isFollowed)
    {
        var result = new List<GameTable>();
        var types = new List<Type> { root };
        for (var i = 0; i < types.Count; i++)
        {
            var owner = GetOwnerProperty(types[i])?.Name;
            var columns = types[i].GetProperties().Where(x => x.Name != owner).Select(CreateColumn).OfType<GameTableColumn>().ToList();
            if (types[i] == typeof(GameConfiguration))
            {
                columns.RemoveAll(x => x.Kind == GameTableColumnKind.Value || x.Target == typeof(PlugInConfiguration));
            }

            result.Add(new(types[i], columns));
            types.AddRange(columns.Where(x => x.Kind >= GameTableColumnKind.Reference && isFollowed(x)).Select(x => x.Target).Distinct().Except(types).ToList());
        }

        return result;
    }

    private static GameTableColumn? CreateColumn(PropertyInfo property)
    {
        if (!property.CanWrite || property.Name == GameTable.IdColumn || PrivateNames.Contains(property.Name) || property.IsDefined(typeof(TransientAttribute), true))
        {
            return null;
        }

        var type = property.PropertyType;
        var itemType = type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ICollection<>) ? type.GetGenericArguments()[0] : null;
        var isPart = property.IsDefined(typeof(MemberOfAggregateAttribute), true) && !SharedParts.Contains((property.ReflectedType!, property.Name));
        var isRequired = property.IsDefined(typeof(System.ComponentModel.DataAnnotations.RequiredAttribute), true)
            && !OptionalNames.Contains((property.ReflectedType!, property.Name));
        return type == typeof(SimpleElement) ? new(property, GameTableColumnKind.Element, type, false, true)
            : IsTable(type) ? new(property, GameTableColumnKind.Reference, type, isPart, isRequired)
            : itemType is not null && IsTable(itemType) ? new(property, GameTableColumnKind.List, itemType, isPart, false)
            : new(property, GameTableColumnKind.Value, type, false, false);
    }

    private static bool IsTable(Type type) => type.IsClass && type.Namespace?.StartsWith(nameof(HNMO), StringComparison.Ordinal) is true;
}
