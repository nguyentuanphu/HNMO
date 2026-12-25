// <copyright file="LoginNameCase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.LoginNames;

/// <summary>How a place writes a login name.</summary>
public enum LoginNameCase
{
    /// <summary>As the account has it.</summary>
    AsIs,

    /// <summary>In small letters.</summary>
    Lower,

    /// <summary>In capital letters.</summary>
    Upper,
}
