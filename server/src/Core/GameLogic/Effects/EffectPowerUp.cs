// <copyright file="EffectPowerUp.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.AttributeSystem;

/// <summary>
/// What an effect does to one attribute.
/// </summary>
/// <param name="Target">The attribute.</param>
/// <param name="Element">The change of its value.</param>
public sealed record EffectPowerUp(AttributeDefinition Target, IElement Element);
