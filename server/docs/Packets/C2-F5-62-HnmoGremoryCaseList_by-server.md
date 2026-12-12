# C2 F5 62 - HnmoGremoryCaseList (by server)

## Is sent when

Sent after HnmoGremoryCaseRequest (F5 61) and after a claim.

## Causes the following actions on the client side

The client fills the Gremory Case window: the Character and Account tabs.

## Structure

| Index | Length | Data Type | Value | Description |
|-------|--------|-----------|-------|-------------|
| 0 | 1 |   Byte   | 0xC2  | [Packet type](PacketTypes.md) |
| 1 | 2 |    Short   |      | Packet header - length of the packet |
| 3 | 1 |    Byte   | 0xF5  | Packet header - packet type identifier |
| 4 | 1 |    Byte   | 0x62  | Packet header - sub packet type identifier |
| 5 |  | String |  | Json; Plain-ASCII JSON: ok, error (when not ok: notLoaded), max (50) and rewards, account rewards first. A reward has id (32 hex digits), auth, storage (account or character), source and sourceEn/sourceVi, name, group, number, level, durability, skill, luck, option, excellent, ancient, sockets, bound, receivedAtUtc and expiresAtUtc (Unix milliseconds; null = no expiry). |