// <copyright file="EditScope.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.Collections.Generic;
using HNMO.DataModel.Composition;
using HNMO.Persistence.EntityFramework.Model;
using Microsoft.EntityFrameworkCore.Metadata;

/// <summary>The types which are needed to edit objects of one type.</summary>
/// <param name="Edited">The type with everything which belongs to it.</param>
/// <param name="ReadOnly">The types to which these refer. They are never changed.</param>
public sealed record EditScope(IReadOnlySet<Type> Edited, IReadOnlySet<Type> ReadOnly)
{
    private static readonly IReadOnlyDictionary<Type, Type> AdditionalTypes = new Dictionary<Type, Type>
    {
        [typeof(GameServerDefinition)] = typeof(GameServerConfiguration),
        [typeof(GameServerEndpoint)] = typeof(GameClientDefinition),
        [typeof(ConnectServerDefinition)] = typeof(GameClientDefinition),
        [typeof(DuelArea)] = typeof(GameMapDefinition),
    };

    /// <summary>Determines the types.</summary>
    /// <param name="model">The model with all types.</param>
    /// <param name="editType">The stored type which is edited.</param>
    /// <returns>The types.</returns>
    public static EditScope Of(IModel model, Type editType)
    {
        var edited = new HashSet<Type>();
        var referenced = new HashSet<Type>();
        var open = new Queue<IEntityType>([model.FindEntityType(editType) ?? throw new ArgumentException($"{editType} has no table.", nameof(editType))]);
        while (open.TryDequeue(out var type))
        {
            if (!edited.Add(type.ClrType))
            {
                continue;
            }

            foreach (var navigation in type.GetNavigations())
            {
                if (IsOwned(navigation))
                {
                    open.Enqueue(navigation.TargetEntityType);
                }
                else
                {
                    // Either a reference to a shared object, or back to the owner.
                    referenced.Add(navigation.TargetEntityType.ClrType);
                }
            }
        }

        if (AdditionalTypes.TryGetValue(editType, out var additional))
        {
            referenced.Add(additional);
        }

        if (model.FindEntityType(typeof(GameConfiguration))!.GetNavigations().Any(x => x.IsCollection && x.TargetEntityType.ClrType == editType))
        {
            referenced.Add(typeof(GameConfiguration));
        }

        referenced.ExceptWith(edited);
        return new(edited, referenced);
    }

    /// <summary>Determines whether a type is needed.</summary>
    /// <param name="type">The type.</param>
    /// <returns><c>true</c>, if it is.</returns>
    public bool Contains(Type type) => this.Edited.Contains(type) || this.ReadOnly.Contains(type);

    private static bool IsOwned(INavigation navigation)
        => navigation.IsCollection
           || (navigation.DeclaringType.ClrType.GetProperty(navigation.Name.StartsWith("Raw", StringComparison.Ordinal) ? navigation.Name[3..] : navigation.Name) is { } property
               && Attribute.IsDefined(property, typeof(MemberOfAggregateAttribute), true));
}
