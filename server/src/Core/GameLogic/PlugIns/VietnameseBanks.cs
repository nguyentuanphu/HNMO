// <copyright file="VietnameseBanks.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Collections.Frozen;

/// <summary>Catalog of Vietnamese domestic bank NAPAS 247 6-digit BIN codes.</summary>
public static class VietnameseBanks
{
    /// <summary>The 6-digit NAPAS BIN for Techcombank.</summary>
    public const string TechcombankBin = "970407";

    /// <summary>The 6-digit NAPAS BIN for Vietcombank.</summary>
    public const string VietcombankBin = "970436";

    private static readonly FrozenDictionary<string, (string Bin, string Code, string Name)> BanksByBin =
        new Dictionary<string, (string Bin, string Code, string Name)>(StringComparer.Ordinal)
        {
            ["970407"] = ("970407", "TCB", "Techcombank"),
            ["970436"] = ("970436", "VCB", "Vietcombank"),
            ["970415"] = ("970415", "ICB", "VietinBank"),
            ["970418"] = ("970418", "BIDV", "BIDV"),
            ["970422"] = ("970422", "MB", "MB Bank"),
            ["970416"] = ("970416", "ACB", "ACB"),
            ["970432"] = ("970432", "VPB", "VPBank"),
            ["970423"] = ("970423", "TPB", "TPBank"),
            ["970403"] = ("970403", "STB", "Sacombank"),
            ["970405"] = ("970405", "VBA", "Agribank"),
            ["970441"] = ("970441", "VIB", "VIB"),
            ["970437"] = ("970437", "HDB", "HDBank"),
            ["970443"] = ("970443", "SHB", "SHB"),
            ["970448"] = ("970448", "OCB", "OCB"),
            ["970426"] = ("970426", "MSB", "MSB"),
            ["970440"] = ("970440", "SEAB", "SeABank"),
            ["970431"] = ("970431", "EIB", "Eximbank"),
            ["970449"] = ("970449", "LPB", "LPBank"),
            ["546034"] = ("546034", "CAKE", "CAKE by VPBank"),
            ["963388"] = ("963388", "TIMO", "Timo"),
        }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>Gets all known Vietnamese bank definitions.</summary>
    public static IReadOnlyList<(string Bin, string Code, string Name)> All { get; } =
        BanksByBin.Values.OrderBy(b => b.Code, StringComparer.Ordinal).ToArray();

    /// <summary>Gets the display name of the bank for <paramref name="bin"/>.</summary>
    /// <param name="bin">The 6-digit NAPAS BIN.</param>
    /// <returns>The bank display name, or empty string if unknown.</returns>
    public static string NameOf(string? bin)
        => !string.IsNullOrWhiteSpace(bin) && BanksByBin.TryGetValue(bin.Trim(), out var info) ? info.Name : string.Empty;

    /// <summary>Gets the short code of the bank for <paramref name="bin"/>.</summary>
    /// <param name="bin">The 6-digit NAPAS BIN.</param>
    /// <returns>The bank short code, or empty string if unknown.</returns>
    public static string CodeOf(string? bin)
        => !string.IsNullOrWhiteSpace(bin) && BanksByBin.TryGetValue(bin.Trim(), out var info) ? info.Code : string.Empty;
}
