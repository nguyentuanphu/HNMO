// <copyright file="IAddExperiencePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Character;

/// <summary>Tells the client about gained experience.</summary>
public interface IAddExperiencePlugIn : IViewPlugIn
{
    /// <summary>Shows gained experience.</summary>
    /// <param name="gainedExperience">The experience.</param>
    /// <param name="killedObject">What was killed for it, if anything.</param>
    /// <param name="experienceType">The kind of experience, or why there is none.</param>
    /// <returns>The task.</returns>
    ValueTask AddExperienceAsync(int gainedExperience, IAttackable? killedObject, ExperienceType experienceType);
}
