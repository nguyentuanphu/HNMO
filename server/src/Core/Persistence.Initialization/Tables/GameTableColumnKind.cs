// <copyright file="GameTableColumnKind.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tables;

/// <summary>What the cells of a column have.</summary>
internal enum GameTableColumnKind
{
    /// <summary>A plain value.</summary>
    Value,

    /// <summary>A number and how it's added.</summary>
    Element,

    /// <summary>The identifier of a row of another table.</summary>
    Reference,

    /// <summary>The identifiers of rows of another table.</summary>
    List,
}
