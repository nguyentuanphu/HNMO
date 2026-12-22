// <copyright file="ItemStatTermState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration.Items;

/// <summary>
/// The states of a term of an item stat.
/// </summary>
public enum ItemStatTermState
{
    /// <summary>The term is not written.</summary>
    NotWritten = 0,

    /// <summary>There is no term.</summary>
    None = 1,

    /// <summary>The term has values.</summary>
    Values = 2,
}
