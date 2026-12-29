// <copyright file="JewelBankEntry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.JewelBank;

/// <summary>Configured jewel currency entry for <see cref="JewelBankPlugIn"/>.</summary>
public sealed class JewelBankEntry
{
    public string Key { get; set; } = string.Empty;

    public string NameEn { get; set; } = string.Empty;

    public string NameVi { get; set; } = string.Empty;

    public byte Group { get; set; }

    public short Number { get; set; }

    public bool Enabled { get; set; } = true;

    public int MaxCapacity { get; set; } = 10_000;
}
