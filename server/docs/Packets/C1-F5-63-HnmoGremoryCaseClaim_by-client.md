# C1 F5 63 - HnmoGremoryCaseClaim (by client)

## Is sent when

Sent by the client when the player claims one reward of the Gremory Case window.

## Causes the following actions on the server side

The server checks the reward (owner, Realm, expiry, auth code), the bag space and that the player isn't busy, then moves the item into the bag and consumes the reward in one database transaction. It answers with HnmoGremoryCaseClaimResult (F5 64) and a fresh HnmoGremoryCaseList (F5 62).

## Structure

| Index | Length | Data Type | Value | Description |
|-------|--------|-----------|-------|-------------|
| 0 | 1 |   Byte   | 0xC1  | [Packet type](PacketTypes.md) |
| 1 | 1 |    Byte   |   24   | Packet header - length of the packet |
| 2 | 1 |    Byte   | 0xF5  | Packet header - packet type identifier |
| 3 | 1 |    Byte   | 0x63  | Packet header - sub packet type identifier |
| 4 | 16 | Binary |  | RewardId; The reward's id: the 16 bytes of the 32 hex digits of the list's "id", in the order they are written. |
| 20 | 4 | IntegerLittleEndian |  | AuthCode; The reward's random auth code ("auth" of the list, 1 to 2147483647). |