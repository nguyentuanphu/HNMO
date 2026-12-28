// <copyright file="DiscordChannelOption.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Discord;

/// <summary>Selectable Discord text channel option for Admin Panel dropdowns (§2.2).</summary>
public sealed record DiscordChannelOption(ulong Id, string Name, string? CategoryName = null);
