// <copyright file="StateStoreArcaBattleDeliveryLedger.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

using HNMO.GameLogic.PlugIns;

/// <summary>
/// <see cref="IHnmoStateStore"/>-backed implementation of <see cref="IArcaBattleDeliveryLedger"/>.
/// Stores delivered <c>arca-reward:{battleId}:{characterName}</c> keys atomically alongside the reward write.
/// </summary>
public sealed class StateStoreArcaBattleDeliveryLedger : IArcaBattleDeliveryLedger
{
    /// <summary>Default receipt file name.</summary>
    public const string DefaultReceiptsFile = "arca-battle-receipts.json";

    private const string SectionKey = "keys";

    private readonly IHnmoStateStore _stateStore;
    private readonly string _fileName;

    /// <summary>Initializes a new instance of the <see cref="StateStoreArcaBattleDeliveryLedger"/> class.</summary>
    /// <param name="stateStore">State store holding reward receipt keys.</param>
    /// <param name="fileName">Optional file name.</param>
    public StateStoreArcaBattleDeliveryLedger(IHnmoStateStore stateStore, string? fileName = null)
    {
        this._stateStore = stateStore ?? throw new ArgumentNullException(nameof(stateStore));
        this._fileName = string.IsNullOrWhiteSpace(fileName) ? DefaultReceiptsFile : fileName;
    }

    /// <inheritdoc />
    public bool? ContainsKey(string deliveryKey)
    {
        if (string.IsNullOrWhiteSpace(deliveryKey))
        {
            return false;
        }

        var normalized = deliveryKey.Trim().ToLowerInvariant();
        try
        {
            var state = this._stateStore.Read<ReceiptState>(this._fileName, SectionKey);
            return state?.Keys.Contains(normalized) == true;
        }
#pragma warning disable CA1031 // Lookup failure must return null so Unknown records are never settled blindly.
        catch
#pragma warning restore CA1031
        {
            return null;
        }
    }

    /// <inheritdoc />
    public bool SaveRewardWithKey(string deliveryKey, Func<bool> saveReward)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deliveryKey);
        ArgumentNullException.ThrowIfNull(saveReward);

        var normalized = deliveryKey.Trim().ToLowerInvariant();
        var saved = false;
        this._stateStore.Update<ReceiptState>(this._fileName, SectionKey, current =>
        {
            var next = current ?? new ReceiptState();
            if (next.Keys.Contains(normalized))
            {
                saved = false;
                return next;
            }

            if (saveReward())
            {
                next.Keys.Add(normalized);
                saved = true;
            }

            return next;
        });

        return saved;
    }

    private sealed class ReceiptState
    {
        public HashSet<string> Keys { get; set; } = new(StringComparer.Ordinal);
    }
}
