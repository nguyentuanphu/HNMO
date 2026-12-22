// <copyright file="ComboStage.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// The progress of a combo.
/// </summary>
public enum ComboStage
{
    /// <summary>No combo was started.</summary>
    Initial,

    /// <summary>The first skill was used.</summary>
    Skill1Used,

    /// <summary>The second skill was used. A different third one completes the combo.</summary>
    Skill2Used,
}
