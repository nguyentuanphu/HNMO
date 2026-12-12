# C2 F5 6B - HnmoStoreSearchResult (by server)

## Is sent when

Sent after HnmoStoreSearchRequest (F5 6A).

## Causes the following actions on the client side

The client's Personal Store Search window lists the matching items and where their stores are.

## Structure

| Index | Length | Data Type | Value | Description |
|-------|--------|-----------|-------|-------------|
| 0 | 1 |   Byte   | 0xC2  | [Packet type](PacketTypes.md) |
| 1 | 2 |    Short   |      | Packet header - length of the packet |
| 3 | 1 |    Byte   | 0xF5  | Packet header - packet type identifier |
| 4 | 1 |    Byte   | 0x6B  | Packet header - sub packet type identifier |
| 5 |  | String |  | Json; Plain-ASCII JSON: query, ok, error, total, truncated and results (seller, store, map, mapName, x, y, name, group, number, level, durability, excellent, price, currency, sellerId) of at most 50 items. |