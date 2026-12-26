# C1 F5 6E - HnmoLevelUpPoints (by server)

## Is sent when

After CharacterInformationExtended or CharacterLevelUpdateExtended, when the character has more than 65,535 unspent level-up points. These two have only 16 bits for them.

## Causes the following actions on the client side

The client takes the points of this message. A client which doesn't know it goes on with 65,535.

## Structure

| Index | Length | Data Type | Value | Description |
|-------|--------|-----------|-------|-------------|
| 0 | 1 |   Byte   | 0xC1  | [Packet type](PacketTypes.md) |
| 1 | 1 |    Byte   |   8   | Packet header - length of the packet |
| 2 | 1 |    Byte   | 0xF5  | Packet header - packet type identifier |
| 3 | 1 |    Byte   | 0x6E  | Packet header - sub packet type identifier |
| 4 | 4 | IntegerLittleEndian |  | LevelUpPoints |