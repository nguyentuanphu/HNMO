// <copyright file="CrywolfAltar.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Crywolf;

using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;

/// <summary>An altar, which an elf can protect.</summary>
/// <param name="index">Its index, beginning with 0.</param>
/// <param name="settings">The settings.</param>
internal sealed class CrywolfAltar(int index, CrywolfEventDefinition settings)
{
    private DateTime _validAt;
    private DateTime _availableAt;

    /// <summary>Gets the index.</summary>
    public int Index => index;

    /// <summary>Gets the number for the texts.</summary>
    public int Number => index + 1;

    /// <summary>Gets the state.</summary>
    public CrywolfAltarState State { get; private set; }

    /// <summary>Gets how many contracts have begun.</summary>
    public int ContractCount { get; private set; }

    /// <summary>Gets the elf who protects it, or wants to.</summary>
    public Player? Contractor { get; private set; }

    /// <summary>Gets the object on the map.</summary>
    public NonPlayerCharacter? Npc { get; private set; }

    /// <summary>Gets a value indicating whether an elf could begin a contract, apart from the time which the altar needs.</summary>
    public bool IsFree => this.State == CrywolfAltarState.None && this.ContractCount < settings.ContractsPerAltar;

    /// <summary>Gets the effect which it has.</summary>
    public CrywolfEffect Effect => this.State switch
    {
        CrywolfAltarState.Contracted => CrywolfEffect.AltarContracted,
        CrywolfAltarState.ContractAttempt => CrywolfEffect.AltarAttempt,
        CrywolfAltarState.Disabled => CrywolfEffect.AltarDisabled,
        _ => CrywolfEffect.AltarEnabled,
    };

    /// <summary>Gets the state as the client knows it, together with the number of contracts which are left.</summary>
    public byte ClientState => (byte)(((byte)this.State << 4) | (Math.Max(0, settings.ContractsPerAltar - this.ContractCount) & 0x0F));

    /// <summary>Begins a contract with a free altar, if that's possible. The elf has to stand exactly on it.</summary>
    /// <param name="player">The player.</param>
    /// <param name="npc">The altar on the map.</param>
    /// <param name="now">The present time.</param>
    /// <returns>What came of it.</returns>
    public CrywolfContractResult TryContract(Player player, NonPlayerCharacter npc, DateTime now)
    {
        if (now < this._availableAt)
        {
            return CrywolfContractResult.Cooldown;
        }

        if (!IsOnAltar(player, npc))
        {
            return CrywolfContractResult.WrongPosition;
        }

        this.ContractCount++;
        (this.State, this.Contractor, this.Npc, this._validAt) = (CrywolfAltarState.ContractAttempt, player, npc, now + settings.ContractDelay);
        return CrywolfContractResult.Success;
    }

    /// <summary>Looks whether the contract has become valid, or has ended.</summary>
    /// <param name="now">The present time.</param>
    /// <returns>What has happened.</returns>
    public CrywolfContractChange Update(DateTime now)
    {
        if (this.Contractor is not { } player)
        {
            return CrywolfContractChange.None;
        }

        var state = player.PlayerState.CurrentState;
        if (!player.IsAlive
            || (state != PlayerState.EnteredWorld && state != PlayerState.NpcDialogOpened)
            || this.Npc is not { } npc
            || !IsOnAltar(player, npc))
        {
            var wasValid = this.State == CrywolfAltarState.Contracted;
            this.State = this.ContractCount >= settings.ContractsPerAltar ? CrywolfAltarState.Disabled : CrywolfAltarState.None;
            (this.Contractor, this._availableAt) = (null, now + settings.AltarCooldown);
            return wasValid ? CrywolfContractChange.Lost : CrywolfContractChange.AttemptFailed;
        }

        if (this.State != CrywolfAltarState.ContractAttempt || now < this._validAt)
        {
            return CrywolfContractChange.None;
        }

        this.State = CrywolfAltarState.Contracted;
        return CrywolfContractChange.Validated;
    }

    /// <summary>Gets the health of the elf who protects it.</summary>
    /// <returns>The present and the highest health.</returns>
    public (double Current, double Maximum) GetHealth()
        => this.Contractor?.Attributes is { } values ? (values[Stats.CurrentHealth], values[Stats.MaximumHealth]) : default;

    private static bool IsOnAltar(Player player, NonPlayerCharacter npc) => player.CurrentMap == npc.CurrentMap && player.Position == npc.Position;
}
