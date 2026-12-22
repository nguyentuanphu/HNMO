// <copyright file="ItemRegistrationOperation.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.NPC;

/// <summary>
/// What happens at the registration of items.
/// </summary>
public enum ItemRegistrationOperation
{
    /// <summary>The dialog opens.</summary>
    OpenRegistrationDialog,

    /// <summary>The item is missing.</summary>
    MissingItem,

    /// <summary>The item was registered.</summary>
    RegistrationCompleted,
}
