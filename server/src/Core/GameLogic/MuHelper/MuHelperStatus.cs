// <copyright file="MuHelperStatus.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MuHelper;

/// <summary>Whether the helper of the client plays for the player.</summary>
public enum MuHelperStatus : byte
{
    /// <summary>It plays.</summary>
    Enabled = 0,

    /// <summary>It doesn't.</summary>
    Disabled = 1,
}
