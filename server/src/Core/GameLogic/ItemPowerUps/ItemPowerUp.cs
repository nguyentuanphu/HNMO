// <copyright file="ItemPowerUp.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.AttributeSystem;

/// <summary>
/// A value which an item adds to an attribute. An element which follows other attributes is disposable. Whoever
/// takes the item off has to dispose it.
/// </summary>
/// <param name="Target">The attribute.</param>
/// <param name="Element">The value.</param>
public readonly record struct ItemPowerUp(AttributeDefinition Target, IElement Element);
