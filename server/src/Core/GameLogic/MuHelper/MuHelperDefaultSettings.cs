// <copyright file="MuHelperDefaultSettings.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MuHelper;

using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>Default Auto-Play (MU Helper) configuration values applied to newly initialized characters.</summary>
public sealed class MuHelperDefaultSettings
{
    private const int BlobLength = 69;

    /// <summary>Gets or sets the default hunting range (0-15).</summary>
    public int HuntingRange { get; set; }

    /// <summary>Gets or sets the default pickup range (0-15).</summary>
    public int ObtainRange { get; set; }

    /// <summary>Gets or sets the default return timeout in seconds.</summary>
    public int MaxSecondsAway { get; set; }

    /// <summary>Gets or sets a value indicating whether returning to the start position defaults to enabled.</summary>
    public bool ReturnToOriginalPosition { get; set; }

    /// <summary>Gets or sets a value indicating whether long-range counter-attack defaults to enabled.</summary>
    public bool LongRangeCounterAttack { get; set; }

    /// <summary>Gets or sets a value indicating whether combo mode defaults to enabled.</summary>
    public bool UseCombo { get; set; }

    /// <summary>Gets or sets a value indicating whether automatic health potion use defaults to enabled.</summary>
    public bool UseHealPotion { get; set; }

    /// <summary>Gets or sets the default potion threshold percentage (0-100).</summary>
    public int PotionThresholdPercent { get; set; }

    /// <summary>Gets or sets a value indicating whether self-healing defaults to enabled.</summary>
    public bool AutoHeal { get; set; }

    /// <summary>Gets or sets the default self-heal threshold percentage (0-100).</summary>
    public int HealThresholdPercent { get; set; }

    /// <summary>Gets or sets a value indicating whether Drain Life defaults to enabled.</summary>
    public bool UseDrainLife { get; set; }

    /// <summary>Gets or sets a value indicating whether party support defaults to enabled.</summary>
    public bool SupportParty { get; set; }

    /// <summary>Gets or sets a value indicating whether party healing defaults to enabled.</summary>
    public bool AutoHealParty { get; set; }

    /// <summary>Gets or sets the default party heal threshold percentage (0-100).</summary>
    public int HealPartyThresholdPercent { get; set; }

    /// <summary>Gets or sets a value indicating whether buff-on-duration defaults to enabled.</summary>
    public bool BuffOnDuration { get; set; }

    /// <summary>Gets or sets a value indicating whether buff duration for party defaults to enabled.</summary>
    public bool BuffDurationForParty { get; set; }

    /// <summary>Gets or sets a value indicating whether Dark Raven automation defaults to enabled.</summary>
    public bool UseDarkRaven { get; set; }

    /// <summary>Gets or sets a value indicating whether repair defaults to enabled.</summary>
    public bool RepairItem { get; set; }

    /// <summary>Gets or sets a value indicating whether picking up all items defaults to enabled.</summary>
    public bool PickAllItems { get; set; }

    /// <summary>Gets or sets a value indicating whether selective pickup defaults to enabled.</summary>
    public bool PickSelectItems { get; set; }

    /// <summary>Gets or sets a value indicating whether jewel pickup defaults to enabled.</summary>
    public bool PickJewel { get; set; }

    /// <summary>Gets or sets a value indicating whether Zen pickup defaults to enabled.</summary>
    public bool PickZen { get; set; }

    /// <summary>Gets or sets a value indicating whether ancient pickup defaults to enabled.</summary>
    public bool PickAncient { get; set; }

    /// <summary>Gets or sets a value indicating whether excellent pickup defaults to enabled.</summary>
    public bool PickExcellent { get; set; }

    /// <summary>Gets or sets a value indicating whether extra named item pickup defaults to enabled.</summary>
    public bool PickExtraItems { get; set; }

    /// <summary>Gets or sets unknown or future JSON fields preserved across round-trips.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }

    /// <summary>Encodes these default settings into the serialized MU Helper binary layout.</summary>
    /// <returns>A 69-byte configuration blob.</returns>
    public byte[] ToConfigurationBlob()
    {
        var blob = new byte[BlobLength];
        var span = blob.AsSpan();

        SetBit(span, 1, 3, this.PickJewel);
        SetBit(span, 1, 4, this.PickAncient);
        SetBit(span, 1, 5, this.PickExcellent);
        SetBit(span, 1, 6, this.PickZen);
        SetBit(span, 1, 7, this.PickExtraItems);

        span[2] = (byte)((Math.Clamp(this.ObtainRange, 0, 15) << 4) | Math.Clamp(this.HuntingRange, 0, 15));
        BinaryPrimitives.WriteUInt16LittleEndian(span[3..], (ushort)Math.Clamp(this.MaxSecondsAway, 0, ushort.MaxValue));

        var potionStep = Math.Clamp(this.PotionThresholdPercent / 10, 0, 15);
        var healStep = Math.Clamp(this.HealThresholdPercent / 10, 0, 15);
        var partyHealStep = Math.Clamp(this.HealPartyThresholdPercent / 10, 0, 15);
        span[23] = (byte)((healStep << 4) | potionStep);
        span[24] = (byte)partyHealStep;

        SetBit(span, 25, 0, this.UseHealPotion);
        SetBit(span, 25, 1, this.AutoHeal);
        SetBit(span, 25, 2, this.UseDrainLife);
        SetBit(span, 25, 3, this.LongRangeCounterAttack);
        SetBit(span, 25, 4, this.ReturnToOriginalPosition);
        SetBit(span, 25, 5, this.UseCombo);
        SetBit(span, 25, 6, this.SupportParty);
        SetBit(span, 25, 7, this.AutoHealParty);

        SetBit(span, 26, 0, this.BuffDurationForParty);
        SetBit(span, 26, 1, this.UseDarkRaven);
        SetBit(span, 26, 2, this.BuffOnDuration);

        SetBit(span, 27, 5, this.RepairItem);
        SetBit(span, 27, 6, this.PickAllItems);
        SetBit(span, 27, 7, this.PickSelectItems);

        return blob;

        static void SetBit(Span<byte> target, int offset, int bit, bool value)
        {
            if (value)
            {
                target[offset] |= (byte)(1 << bit);
            }
        }
    }
}
