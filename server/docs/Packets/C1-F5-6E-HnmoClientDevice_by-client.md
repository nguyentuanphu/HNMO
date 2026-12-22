# C1 F5 6E - HnmoClientDevice (by client)

## Is sent when

The game has connected to the game server, just before it logs in.

## Causes the following actions on the server side

The server remembers which browser or desktop client the connection belongs to, for the window limit per computer. It sends no answer.

## Structure

| Index | Length | Data Type | Value | Description |
|-------|--------|-----------|-------|-------------|
| 0 | 1 |   Byte   | 0xC1  | [Packet type](PacketTypes.md) |
| 1 | 1 |    Byte   |   40   | Packet header - length of the packet |
| 2 | 1 |    Byte   | 0xF5  | Packet header - packet type identifier |
| 3 | 1 |    Byte   | 0x6E  | Packet header - sub packet type identifier |
| 4 | 36 | String |  | DeviceId; The random id which the browser or the desktop client keeps, as a UUID. |