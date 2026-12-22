// <copyright file="StackKind.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>What happens when one stack is moved onto another.</summary>
public enum StackKind
{
    /// <summary>Nothing changes.</summary>
    None,

    /// <summary>The moved stack goes into the other one completely.</summary>
    Full,

    /// <summary>The moved stack fills up the other one and keeps the rest.</summary>
    Partial,
}
