// <copyright file="GameTableElement.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tables;

using HNMO.AttributeSystem;

/// <summary>A number and how it's added.</summary>
/// <param name="Value">The number.</param>
/// <param name="AggregateType">How it's added.</param>
internal sealed record GameTableElement(float Value, AggregateType AggregateType);
