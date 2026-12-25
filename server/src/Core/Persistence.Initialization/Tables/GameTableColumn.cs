// <copyright file="GameTableColumn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tables;

using System.Reflection;

/// <summary>A column of a table.</summary>
/// <param name="Property">The property which has the value. Its name is the name of the column.</param>
/// <param name="Kind">What the cells have.</param>
/// <param name="Target">The kind of value, or the class of the other table.</param>
/// <param name="IsPart">Whether the rows of the other table belong to this one.</param>
/// <param name="IsRequired">Whether each row has to point to another one.</param>
internal sealed record GameTableColumn(PropertyInfo Property, GameTableColumnKind Kind, Type Target, bool IsPart, bool IsRequired)
{
    /// <summary>Gets the name.</summary>
    public string Name => this.Property.Name;
}
