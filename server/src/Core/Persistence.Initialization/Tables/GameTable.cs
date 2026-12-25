// <copyright file="GameTable.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tables;

/// <summary>A table with all objects of a class.</summary>
/// <param name="Type">The class.</param>
/// <param name="Columns">The columns, besides the identifier.</param>
internal sealed record GameTable(Type Type, IReadOnlyList<GameTableColumn> Columns)
{
    /// <summary>The name of the first column.</summary>
    public const string IdColumn = "Id";

    /// <summary>Gets the name.</summary>
    public string Name => this.Type.Name;

    /// <summary>Gets the name of the file.</summary>
    public string FileName => $"{this.Name}.json";

    /// <summary>Gets the names of all columns.</summary>
    public IEnumerable<string> ColumnNames => this.Columns.Select(x => x.Name).Prepend(IdColumn);
}
