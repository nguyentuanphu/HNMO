# C1 F5 61 - HnmoGremoryCaseRequest (by client)

## Is sent when

Sent by the client when the Gremory Case window opens, and after a claim to refresh it.

## Causes the following actions on the server side

The server loads the character's and the account's rewards of this Realm (expired ones are removed) and answers with HnmoGremoryCaseList (F5 62).

## Structure

| Index | Length | Data Type | Value | Description |
|-------|--------|-----------|-------|-------------|
| 0 | 1 |   Byte   | 0xC1  | [Packet type](PacketTypes.md) |
| 1 | 1 |    Byte   |   4   | Packet header - length of the packet |
| 2 | 1 |    Byte   | 0xF5  | Packet header - packet type identifier |
| 3 | 1 |    Byte   | 0x61  | Packet header - sub packet type identifier |