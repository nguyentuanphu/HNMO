# C1 F5 6C - HnmoMuRummyCommand (by client)

## Is sent when

Sent by the client's Event Inventory / MU Rummy window: status, combine, start, match or finish.

## Causes the following actions on the server side

The server validates the action against the character's persisted Mu Rummy state and inventory and answers with HnmoMuRummyState (F5 6D).

## Structure

| Index | Length | Data Type | Value | Description |
|-------|--------|-----------|-------|-------------|
| 0 | 1 |   Byte   | 0xC1  | [Packet type](PacketTypes.md) |
| 1 | 1 |    Byte   |      | Packet header - length of the packet |
| 2 | 1 |    Byte   | 0xF5  | Packet header - packet type identifier |
| 3 | 1 |    Byte   | 0x6C  | Packet header - sub packet type identifier |
| 4 |  | String |  | Json; Plain-ASCII JSON: action (status, combine, start, match, finish), optional rev, and optional slots array (three 1-based hand indices). |