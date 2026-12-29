// <copyright file="ItemMoveKinds.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>Categorizes item movements recorded for auditing.</summary>
public enum ItemMoveKinds
{
    /// <summary>An item was removed because its time limit expired.</summary>
    Expired = 1,
}
