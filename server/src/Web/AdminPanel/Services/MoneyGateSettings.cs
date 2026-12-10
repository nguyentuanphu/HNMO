// <copyright file="MoneyGateSettings.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.Text.Json;
using HNMO.GameLogic.PlugIns;

/// <summary>
/// Explicit host-level switches for real-money payment and escrow gates (i083).
/// Every gate defaults to OFF (<see langword="false"/>) until explicitly enabled by the owner.
/// </summary>
/// <param name="BankTopUp">Whether live VietQR bank top-ups are enabled.</param>
/// <param name="DirectVndEscrow">Whether direct P2P VND escrow contracts are enabled.</param>
/// <param name="HostVndEscrow">Whether host-mediated VND escrow contracts are enabled.</param>
/// <param name="TradeCredit">Whether convertible Trade Credit is enabled.</param>
/// <param name="LiveCardPayments">Whether live card payments are enabled (must stay false without owner opt-in).</param>
/// <param name="PayOs">Whether live PayOS transfers are enabled (must stay false without owner opt-in).</param>
internal sealed record MoneyGateFlags(
    bool BankTopUp = false,
    bool DirectVndEscrow = false,
    bool HostVndEscrow = false,
    bool TradeCredit = false,
    bool LiveCardPayments = false,
    bool PayOs = false)
{
    /// <summary>
    /// Gets the default state where every real-money gate is OFF.
    /// </summary>
    public static MoneyGateFlags AllOff { get; } = new();

    /// <summary>
    /// Gets a value indicating whether any real-money gate is enabled.
    /// </summary>
    public bool IsAnyRealMoneyGateEnabled =>
        this.BankTopUp
        || this.DirectVndEscrow
        || this.HostVndEscrow
        || this.TradeCredit
        || this.LiveCardPayments
        || this.PayOs;
}

/// <summary>
/// Reads the persisted <see cref="MoneyGateFlags"/> from <see cref="HnmoStateStore"/>, defaulting to all OFF.
/// </summary>
/// <param name="state">The host state store.</param>
internal sealed class MoneyGateSettingsStore(HnmoStateStore state)
{
    private const string Section = "moneyGates";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Reads the current money gate flags; returns <see cref="MoneyGateFlags.AllOff"/> when unconfigured.
    /// </summary>
    /// <returns>The current <see cref="MoneyGateFlags"/>.</returns>
    public MoneyGateFlags Read() => state.ReadSection<MoneyGateFlags>(Section, JsonOptions) ?? MoneyGateFlags.AllOff;
}
