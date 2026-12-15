# C2 F5 2B - HnmoKickNotice (by server)

## Is sent when

Sent when an administrator or host disconnects an online player.

## Causes the following actions on the client side

The client disables auto-reconnect and shows the bilingual kick message.

## Structure

| Index | Length | Data Type | Value | Description |
|-------|--------|-----------|-------|-------------|
| 0 | 1 |   Byte   | 0xC2  | [Packet type](PacketTypes.md) |
| 1 | 2 |    Short   |      | Packet header - length of the packet |
| 3 | 1 |    Byte   | 0xF5  | Packet header - packet type identifier |
| 4 | 1 |    Byte   | 0x2B  | Packet header - sub packet type identifier |
| 5 |  | String |  | Json; UTF-8 JSON payload containing reasonEn, reasonVi, and blockMinutes. |