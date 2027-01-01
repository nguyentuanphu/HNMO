// <copyright file="CharacterSlotEditValidation.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Character;

/// <summary>Result of validating an admin character-slot edit batch.</summary>
/// <param name="IsAllowed">Whether the slot edit batch is valid.</param>
/// <param name="ErrorCode">Empty on success; otherwise a short code.</param>
/// <param name="MessageEn">English message.</param>
/// <param name="MessageVi">Vietnamese message.</param>
public sealed record CharacterSlotEditValidation(bool IsAllowed, string ErrorCode, string MessageEn, string MessageVi);
