# C2 D2 16 - CashShopPricesExtended (by server)

## Is sent when

The player opened the cash shop, and again when a purchase was refused because the host changed the package since then. A long list is sent in several messages.

## Causes the following actions on the client side

When all prices of the list arrived, the client shows them instead of the ones of its script and answers with CashShopPricesShownExtended. Until then, it shows the prices of its script.

## Structure

| Index | Length | Data Type | Value | Description |
|-------|--------|-----------|-------|-------------|
| 0 | 1 |   Byte   | 0xC2  | [Packet type](PacketTypes.md) |
| 1 | 2 |    Short   |      | Packet header - length of the packet |
| 3 | 1 |    Byte   | 0xD2  | Packet header - packet type identifier |
| 4 | 1 |    Byte   | 0x16  | Packet header - sub packet type identifier |
| 5 | 4 | IntegerLittleEndian |  | ListNumber; The number of the list. All messages of a list have the same number; a message with another number begins a new list. |
| 9 | 2 | ShortLittleEndian |  | TotalCount; The number of prices of the whole list. |
| 11 | 2 | ShortLittleEndian |  | FirstIndex; The index of the first price of this message in the whole list. |
| 13 | 2 | ShortLittleEndian |  | Count; The number of prices in this message. |
| 15 | CashShopPrice.Length * Count | Array of CashShopPrice |  | Prices |

### CashShopPrice Structure

The price of a package, or of one of its price options.

Length: 16 Bytes

| Index | Length | Data Type | Value | Description |
|-------|--------|-----------|-------|-------------|
| 0 | 4 | IntegerLittleEndian |  | PackageSequence; The package sequence number of the script. |
| 4 | 4 | IntegerLittleEndian |  | PriceSequence; The price sequence number of the price option; 0, if it is the price of the whole package. |
| 8 | 4 | IntegerLittleEndian |  | Price; The price. |
| 12 | 4 | IntegerLittleEndian |  | CoinIndex; The cash type of the coin, as in the script: 508 = WCoin (C), 509 = WCoin (P), 0 = Goblin Points. |