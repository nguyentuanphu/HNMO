# C1 F5 6A - HnmoStoreSearchRequest (by client)

## Is sent when

Sent by the client's Personal Store Search window when the player searches.

## Causes the following actions on the server side

The server searches the items of every open personal store on this server by item name (bound items are never listed) and answers with HnmoStoreSearchResult (F5 6B). Buying still means walking to the store.

## Structure

| Index | Length | Data Type | Value | Description |
|-------|--------|-----------|-------|-------------|
| 0 | 1 |   Byte   | 0xC1  | [Packet type](PacketTypes.md) |
| 1 | 1 |    Byte   |      | Packet header - length of the packet |
| 2 | 1 |    Byte   | 0xF5  | Packet header - packet type identifier |
| 3 | 1 |    Byte   | 0x6A  | Packet header - sub packet type identifier |
| 4 |  | String |  | Query; The item name (or part of it) to search for, plain text, at most 40 characters. |