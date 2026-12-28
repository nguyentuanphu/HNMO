// <copyright file="SocketViewModel.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Components.ItemEdit;

/// <summary>Represents a single item socket slot and its assigned <see cref="SocketOptionViewModel"/> (§2.1.3).</summary>
/// <param name="SlotIndex">The zero-based socket slot index.</param>
/// <param name="SelectedOption">The assigned socket option, or <c>null</c> if empty.</param>
public sealed record SocketViewModel(int SlotIndex, SocketOptionViewModel? SelectedOption = null);
