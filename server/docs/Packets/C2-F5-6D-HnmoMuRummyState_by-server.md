# C2 F5 6D - HnmoMuRummyState (by server)

## Is sent when

Sent after HnmoMuRummyCommand (F5 6C).

## Causes the following actions on the client side

The client's Event Inventory / MU Rummy window updates with the server-confirmed hand, score, card pieces, card decks, and result.

## Structure

| Index | Length | Data Type | Value | Description |
|-------|--------|-----------|-------|-------------|
| 0 | 1 |   Byte   | 0xC2  | [Packet type](PacketTypes.md) |
| 1 | 2 |    Short   |      | Packet header - length of the packet |
| 3 | 1 |    Byte   | 0xF5  | Packet header - packet type identifier |
| 4 | 1 |    Byte   | 0x6D  | Packet header - sub packet type identifier |
| 5 |  | String |  | Json; Plain-ASCII JSON: action, ok, enabled, error, message, pieces, requiredPieces, decks, active, rev, score, deckLeft, rewardScoreFirst, rewardScoreSecond, hand (color, number), reward. |