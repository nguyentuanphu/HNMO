// <copyright file="PlayerViews.CastleSiege.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Players;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Views.CastleSiege;

/// <summary>What the client is told about the castle siege.</summary>
internal sealed partial class PlayerViews : ICastleSiegeRegistrationResultPlugIn, ICastleSiegeRegistrationStatePlugIn, ICastleSiegeMarkRegistrationResultPlugIn,
    ICastleSiegeNpcListPlugIn, ICastleSiegeNpcOperationResultPlugIn, ICastleSiegeTaxInfoPlugIn, ICastleSiegeTaxChangeResultPlugIn, ICastleSiegeTributeWithdrawResultPlugIn,
    ICastleSiegeHuntZoneResultPlugIn, ICastleSiegeHuntZoneGuardInfoPlugIn, ICastleSiegeCommandPlugIn, ICastleSiegeOwnerLogoPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowRegistrationResultAsync(CastleSiegeRegistrationResult result, string guildName) => this.Write($"siege register {result} {guildName}");

    /// <inheritdoc />
    public ValueTask ShowUnregistrationResultAsync(CastleSiegeUnregistrationResult result, bool isGivingUp, string guildName) => this.Write($"siege unregister {result} {isGivingUp} {guildName}");

    /// <inheritdoc />
    public ValueTask ShowRegistrationStateAsync(CastleSiegeRegistrationStateResult result, string guildName, int marks, bool isGivingUp, byte registrationRank)
        => this.Write($"siege registration {result} {guildName} {marks} {registrationRank}");

    /// <inheritdoc />
    public ValueTask ShowMarkRegistrationResultAsync(CastleSiegeMarkRegistrationResult result, string guildName, int marks) => this.Write($"siege mark {result} {guildName} {marks}");

    /// <inheritdoc />
    public ValueTask ShowNpcListAsync(IReadOnlyList<CastleSiegeNpcInfo> npcs)
        => this.Write($"structures {string.Join(", ", npcs.Select(x => $"{x.Number}/{x.InstanceId} {x.DefenseLevel}+{x.RegenerationLevel} {x.CurrentHealth}/{x.MaximumHealth} {x.IsAlive}"))}".Trim());

    /// <inheritdoc />
    public ValueTask ShowBuyResultAsync(CastleSiegeNpcOperationResult result, uint npcNumber, uint npcIndex) => this.Write($"structure bought {result} {npcNumber}/{npcIndex}");

    /// <inheritdoc />
    public ValueTask ShowRepairResultAsync(CastleSiegeNpcOperationResult result, uint npcNumber, uint npcIndex, int currentHealth, int maximumHealth)
        => this.Write($"structure repaired {result} {npcNumber}/{npcIndex} {currentHealth}/{maximumHealth}");

    /// <inheritdoc />
    public ValueTask ShowUpgradeResultAsync(CastleSiegeNpcOperationResult result, uint npcNumber, uint npcIndex, CastleSiegeUpgradeType upgradeType, byte upgradeLevel)
        => this.Write($"structure upgraded {result} {npcNumber}/{npcIndex} {upgradeType} {upgradeLevel}");

    /// <inheritdoc />
    public ValueTask ShowGateInterfaceAsync(CastleSiegeNpcOperationResult result, ushort gateIndex) => this.Write($"gate {result} {gateIndex}");

    /// <inheritdoc />
    public ValueTask ShowGateOperationResultAsync(CastleSiegeNpcOperationResult result, bool isOpen, ushort gateIndex) => this.Write($"gate operated {result} {isOpen} {gateIndex}");

    /// <inheritdoc />
    public ValueTask ShowGateStateAsync(bool isOpen, ushort gateIndex) => this.Write($"gate state {isOpen} {gateIndex}");

    /// <inheritdoc />
    public ValueTask ShowTaxInfoAsync(CastleSiegeRequestResult result, byte chaosTaxRate, byte storeTaxRate, long tributeMoney) => this.Write($"siege taxes {result} {chaosTaxRate} {storeTaxRate} {tributeMoney}");

    /// <inheritdoc />
    public ValueTask ShowTaxChangeResultAsync(CastleSiegeRequestResult result, CastleSiegeTaxType taxType, uint taxRate) => this.Write($"siege tax {result} {taxType} {taxRate}");

    /// <inheritdoc />
    public ValueTask ShowTaxRateUpdateAsync(CastleSiegeTaxType taxType, byte taxRate) => this.Write($"new tax {taxType} {taxRate}");

    /// <inheritdoc />
    public ValueTask ShowTributeWithdrawResultAsync(CastleSiegeRequestResult result, long amount) => this.Write($"tribute {result} {amount}");

    /// <inheritdoc />
    public ValueTask ShowEntranceSettingResultAsync(CastleSiegeRequestResult result, bool isPublic) => this.Write($"hunt zone {result} {isPublic}");

    /// <inheritdoc />
    public ValueTask ShowEnterResultAsync(bool success) => this.Write($"hunt zone entered {success}");

    /// <inheritdoc />
    public ValueTask ShowHuntZoneGuardInfoAsync(CastleSiegeHuntZoneAccessType accessType, bool isPublic, int currentPrice, int maximumPrice, int priceStep)
        => this.Write($"hunt zone guard {accessType} {isPublic} {currentPrice} {maximumPrice} {priceStep}");

    /// <inheritdoc />
    public ValueTask ShowGuildCommandAsync(byte team, byte positionX, byte positionY, CastleSiegeCommandType command) => this.Write($"siege command {team} {positionX} {positionY} {command}");

    /// <inheritdoc />
    public ValueTask ShowOwnerLogoAsync(ReadOnlyMemory<byte> logo) => this.Write($"siege logo {Convert.ToHexString(logo.Span)}".Trim());
}
