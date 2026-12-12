# C2 F5 64 - HnmoGremoryCaseClaimResult (by server)

## Is sent when

Sent after HnmoGremoryCaseClaim (F5 63).

## Causes the following actions on the client side

On ok the client removes the reward's row; otherwise it keeps the row and shows the message.

## Structure

| Index | Length | Data Type | Value | Description |
|-------|--------|-----------|-------|-------------|
| 0 | 1 |   Byte   | 0xC2  | [Packet type](PacketTypes.md) |
| 1 | 2 |    Short   |      | Packet header - length of the packet |
| 3 | 1 |    Byte   | 0xF5  | Packet header - packet type identifier |
| 4 | 1 |    Byte   | 0x64  | Packet header - sub packet type identifier |
| 5 |  | String |  | Json; Plain-ASCII JSON: id, ok, error (notLoaded, notFound, gone, noSpace, busy, saveFailed) and message (in the player's language). |