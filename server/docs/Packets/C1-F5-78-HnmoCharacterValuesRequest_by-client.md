# C1 F5 78 - HnmoCharacterValuesRequest (by client)

## Is sent when

The character window is open: when it opens and then once a second.

## Causes the following actions on the server side

The server answers with HnmoCharacterValues (F5 79).

## Structure

| Index | Length | Data Type | Value | Description |
|-------|--------|-----------|-------|-------------|
| 0 | 1 |   Byte   | 0xC1  | [Packet type](PacketTypes.md) |
| 1 | 1 |    Byte   |   4   | Packet header - length of the packet |
| 2 | 1 |    Byte   | 0xF5  | Packet header - packet type identifier |
| 3 | 1 |    Byte   | 0x78  | Packet header - sub packet type identifier |