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

    private static readonly FrozenDictionary<string, BankInfo> BanksByBin = new Dictionary<string, BankInfo>(StringComparer.Ordinal)
    {
        ["970407"] = new("970407", "TCB", "Techcombank"),
        ["970436"] = new("970436", "VCB", "Vietcombank"),
        ["970415"] = new("970415", "ICB", "VietinBank"),
        ["970418"] = new("970418", "BIDV", "BIDV"),
        ["970422"] = new("970422", "MB", "MB Bank"),
        ["970416"] = new("970416", "ACB", "ACB"),
        ["970432"] = new("970432", "VPB", "VPBank"),
        ["970423"] = new("970423", "TPB", "TPBank"),
        ["970403"] = new("970403", "STB", "Sacombank"),
        ["970405"] = new("970405", "VBA", "Agribank"),
        ["970441"] = new("970441", "VIB", "VIB"),
        ["970437"] = new("970437", "HDB", "HDBank"),
        ["970443"] = new("970443", "SHB", "SHB"),
        ["970448"] = new("970448", "OCB", "OCB"),
        ["970426"] = new("970426", "MSB", "MSB"),
        ["970440"] = new("970440", "SEAB", "SeABank"),
        ["970431"] = new("970431", "EIB", "Eximbank"),
        ["970449"] = new("970449", "LPB", "LPBank"),
        ["546034"] = new("546034", "CAKE", "CAKE by VPBank"),
        ["963388"] = new("963388", "TIMO", "Timo"),
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>Gets all known Vietnamese bank definitions.</summary>
    public static IReadOnlyList<BankInfo> All { get; } = BanksByBin.Values.OrderBy(b => b.ShortName, StringComparer.Ordinal).ToArray();

    /// <summary>Looks up a bank definition by 6-digit BIN.</summary>
    /// <param name="bin">The 6-digit BIN.</param>
    /// <returns>The matching <see cref="BankInfo"/>, or <c>null</c> if unknown.</returns>
    public static BankInfo? FindByBin(string? bin)
        => string.IsNullOrWhiteSpace(bin) ? null : BanksByBin.GetValueOrDefault(bin.Trim());

    /// <summary>Metadata for a Vietnamese bank supporting NAPAS 247.</summary>
    /// <param name="Bin">The 6-digit NAPAS BIN.</param>
    /// <param name="ShortName">The bank short code.</param>
    /// <param name="Name">The bank display name.</param>
    public sealed record BankInfo(string Bin, string ShortName, string Name);
}
