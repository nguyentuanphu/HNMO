// <copyright file="FullyQualifyingCSharpHelper.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.DesignTime;

using System.Collections.Generic;
using HNMO.Persistence.EntityFramework.Model;
using Microsoft.EntityFrameworkCore.Design.Internal;
using Microsoft.EntityFrameworkCore.Storage;

/// <summary>Writes the names of types. A stored type has the same name as the one of the data model from which it derives, so that both need their namespaces.</summary>
/// <param name="typeMappingSource">Knows how types are stored.</param>
#pragma warning disable EF1001 // There's no public class which writes the code.
public class FullyQualifyingCSharpHelper(ITypeMappingSource typeMappingSource) : CSharpHelper(typeMappingSource)
{
    private static readonly HashSet<string> StoredNames = [.. typeof(Account).Assembly.GetTypes().Where(x => x.Namespace == typeof(Account).Namespace).Select(x => x.Name)];

    /// <inheritdoc />
    public override string Reference(Type type, bool? fullName = null)
        => base.Reference(type, IsAmbiguous(type) ? true : fullName);
#pragma warning restore EF1001

    private static bool IsAmbiguous(Type type)
        => (StoredNames.Contains(type.Name) && type.Namespace?.StartsWith("HNMO.", StringComparison.Ordinal) is true) || type.GetGenericArguments().Any(IsAmbiguous);
}
