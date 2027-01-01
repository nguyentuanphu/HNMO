// <copyright file="LiveApplyResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Administration;

/// <summary>Result of attempting to apply a saved live-reloadable setting in memory.</summary>
/// <param name="Applied">True when the new value was applied live.</param>
/// <param name="PreviousConfigRetained">True when live apply failed and the previous valid in-memory config remained active.</param>
/// <param name="MessageEn">English status/failure notice.</param>
/// <param name="MessageVi">Vietnamese status/failure notice.</param>
public sealed record LiveApplyResult(bool Applied, bool PreviousConfigRetained, string MessageEn, string MessageVi);
