// <copyright file="DropTestRow.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Components.ItemDrops;

/// <summary>One line of the result of the <see cref="DropTestCard"/>.</summary>
/// <param name="Picture">The item whose picture is shown; <see langword="null"/> for none.</param>
/// <param name="Name">What dropped.</param>
/// <param name="Detail">Its options in words, or an empty text.</param>
/// <param name="Count">How often.</param>
/// <param name="Share">The share of the kills, as text.</param>
internal sealed record DropTestRow((byte Group, short Number)? Picture, string Name, string Detail, int Count, string Share);
