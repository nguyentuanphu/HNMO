// <copyright file="Step.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Map.Map;

/// <summary>Movement step sent by <c>ObjectMovedPlugIn</c> (§3.5).</summary>
/// <param name="X">The X coordinate.</param>
/// <param name="Y">The Y coordinate.</param>
/// <param name="Direction">The direction (0..8).</param>
public sealed record Step(byte X, byte Y, int Direction);
