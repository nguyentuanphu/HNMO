# C1 D2 16 - CashShopPricesShownExtended (by client)

## Is sent when

The client got a whole list of prices (CashShopPricesExtended) and shows it. Windows which still show another price are closed before.

## Causes the following actions on the server side

From now on, the server takes the prices of this list for a purchase.

## Structure

| Index | Length | Data Type | Value | Description |
|-------|--------|-----------|-------|-------------|
| 0 | 1 |   Byte   | 0xC1  | [Packet type](PacketTypes.md) |
| 1 | 1 |    Byte   |   8   | Packet header - length of the packet |
| 2 | 1 |    Byte   | 0xD2  | Packet header - packet type identifier |
| 3 | 1 |    Byte   | 0x16  | Packet header - sub packet type identifier |
| 4 | 4 | IntegerLittleEndian |  | ListNumber; The number of the list. |