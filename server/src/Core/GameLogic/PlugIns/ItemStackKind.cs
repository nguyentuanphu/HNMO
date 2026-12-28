// <copyright file="ItemStackKind.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

/// <summary>A configurable category of stackable items.</summary>
public class ItemStackKind
{
    /// <summary>Gets or sets the unique kind key.</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>Gets or sets the English name.</summary>
    public string NameEn { get; set; } = string.Empty;

    /// <summary>Gets or sets the Vietnamese name.</summary>
    public string NameVi { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether all accounts can stack this kind without unlocking.</summary>
    public bool Free { get; set; }

    /// <summary>Gets or sets the stack size limit (up to 255).</summary>
    public int Limit { get; set; } = 255;

    /// <summary>Gets or sets the coin price to unlock this kind.</summary>
    public int UnlockPrice { get; set; } = 500;

    /// <summary>Gets or sets item specifications formatted as <c>group:number</c> or <c>group:start-end</c>.</summary>
    public List<string> Items { get; set; } = [];
}
