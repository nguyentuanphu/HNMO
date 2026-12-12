# C2 F5 66 - HnmoGremoryCaseNotice (by server)

## Is sent when

Sent to an online player when a reward lands in the Gremory Case of the character or the account.

## Causes the following actions on the client side

The client tells the player and refreshes the window when it is open.

## Structure

| Index | Length | Data Type | Value | Description |
|-------|--------|-----------|-------|-------------|
| 0 | 1 |   Byte   | 0xC2  | [Packet type](PacketTypes.md) |
| 1 | 2 |    Short   |      | Packet header - length of the packet |
| 3 | 1 |    Byte   | 0xF5  | Packet header - packet type identifier |
| 4 | 1 |    Byte   | 0x66  | Packet header - sub packet type identifier |
| 5 |  | String |  | Json; Plain-ASCII JSON: storage, name, sourceEn, sourceVi and message (in the player's language). |