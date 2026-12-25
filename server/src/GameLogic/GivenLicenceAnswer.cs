// <copyright file="GivenLicenceAnswer.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>The hub's answer to the question whether there is a licence for this server's account.</summary>
/// <param name="Outcome">What came of it.</param>
/// <param name="Licence">The licence file, only with <see cref="GivenLicenceOutcome.Given"/>.</param>
public sealed record GivenLicenceAnswer(GivenLicenceOutcome Outcome, string? Licence = null);
