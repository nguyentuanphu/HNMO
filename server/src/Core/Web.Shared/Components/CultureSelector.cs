// <copyright file="CultureSelector.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Components;

using Microsoft.AspNetCore.Components;

/// <summary>EN + VI language selector under R0 (§2.1.3).</summary>
public sealed class CultureSelector : ComponentBase
{
    /// <summary>Supported UI culture codes under R0.</summary>
    public static readonly IReadOnlyList<string> SupportedCultures = ["en", "vi"];
}
