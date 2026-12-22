// <copyright file="StackResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>The sizes of two stacks after one was moved onto the other.</summary>
/// <param name="Kind">What happened.</param>
/// <param name="Source">The size of the moved stack.</param>
/// <param name="Target">The size of the other stack.</param>
public readonly record struct StackResult(StackKind Kind, int Source, int Target);
