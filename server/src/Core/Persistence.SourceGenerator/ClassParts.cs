// <copyright file="ClassParts.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.SourceGenerator;

using System.Reflection;
using System.Text;
using HNMO.Annotations;

/// <summary>Writes the parts which all stored classes have.</summary>
internal static class ClassParts
{
    private const string Configuration = "global::HNMO.DataModel.Configuration.GameConfiguration";

    /// <summary>Adds the constructors of the type, and an empty one, if the type has one for its heirs.</summary>
    /// <param name="members">The members.</param>
    /// <param name="type">The type of the data model.</param>
    /// <param name="getStatement">Gets what a constructor has to do with a parameter, if there is something.</param>
    public static void AddConstructors(this List<string> members, Type type, Func<ParameterInfo, string?>? getStatement = null)
    {
        var constructors = type.GetConstructors().Where(x => x.GetParameters().Length > 0).ToList();
        if (constructors.Count > 0 && type.GetConstructor(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, Type.EmptyTypes) is not null)
        {
            members.Add($$"""
                public {{type.Name}}()
                {
                }
                """);
        }

        members.AddRange(constructors.Select(x =>
        {
            var statements = string.Concat(x.GetParameters().Select(parameter => getStatement?.Invoke(parameter) is { } statement ? $"\n    {statement}" : string.Empty));
            return $"public {type.Name}({x.Parameters()})\n    : base({string.Join(", ", x.GetParameters().Select(parameter => $"@{parameter.Name}"))})\n{{{statements}\n}}";
        }));
    }

    /// <summary>Adds the two methods for a copy, if the type can be copied.</summary>
    /// <param name="members">The members.</param>
    /// <param name="type">The type of the data model.</param>
    public static void AddClone(this List<string> members, Type type)
    {
        var name = type.Name;

        // Only an attribute of the type itself counts. ChatServerEndpoint has just the one of its base type, whose clone it keeps.
        if (type.IsDefined(typeof(CloneableAttribute), false))
        {
            members.Add($$"""
                public override {{type.FullName()}} Clone({{Configuration}} gameConfiguration)
                {
                    var clone = new {{name}}();
                    clone.AssignValuesOf(this, gameConfiguration);
                    return clone;
                }
                """);
            members.Add($$"""
                public override void AssignValuesOf({{type.FullName()}} other, {{Configuration}} gameConfiguration)
                {
                    base.AssignValuesOf(other, gameConfiguration);
                    this.Id = other.GetId();
                }
                """);
        }
    }

    /// <summary>Gets how the setter can be reached.</summary>
    /// <param name="property">The property.</param>
    /// <returns>The words before "set", or <c>null</c> without a setter.</returns>
    public static string? SetterAccess(this PropertyInfo property) => property.SetMethod switch
    {
        { IsPublic: true } => string.Empty,
        { IsFamily: true } => "protected ",
        _ => null,
    };

    /// <summary>Gets the name of the stored class. The guild of the interfaces has none, but the one of the data model below it has the same name.</summary>
    /// <param name="type">The type of the data model.</param>
    /// <returns>The name.</returns>
    /// <exception cref="InvalidOperationException">There is no stored class.</exception>
    public static string StoredName(this Type type) => ModelTypes.All.Any(x => x.Name == type.Name && x.IsAssignableTo(type))
        ? type.Name
        : throw new InvalidOperationException($"There is no stored class for {type}.");

    /// <summary>Closes a class after its members.</summary>
    /// <param name="source">The source up to the bracket which opens the class.</param>
    /// <param name="members">The members.</param>
    /// <returns>The whole source.</returns>
    public static string AppendMembers(this StringBuilder source, IEnumerable<string> members)
        => source
            .Append('\n')
            .AppendJoin("\n\n", members.Select(member => string.Join('\n', member.ReplaceLineEndings("\n").Split('\n').Select(line => line.Length == 0 ? line : $"    {line}"))))
            .Append("\n}\n")
            .Replace("\r\n", "\n")
            .ToString();
}
