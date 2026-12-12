# C2 F5 68 - HnmoMatchingState (by server)

## Is sent when

Sent after HnmoMatchingCommand (F5 67).

## Causes the following actions on the client side

The client's Party / Guild Matching window shows the listings, its own listing, its applicants and the result.

## Structure

| Index | Length | Data Type | Value | Description |
|-------|--------|-----------|-------|-------------|
| 0 | 1 |   Byte   | 0xC2  | [Packet type](PacketTypes.md) |
| 1 | 2 |    Short   |      | Packet header - length of the packet |
| 3 | 1 |    Byte   | 0xF5  | Packet header - packet type identifier |
| 4 | 1 |    Byte   | 0x68  | Packet header - sub packet type identifier |
| 5 |  | String |  | Json; Plain-ASCII JSON: kind, action, ok, error, message (in the player's language), listings (id, leader, title, minLevel, maxLevel, members, guild, mine), myListingId, myApplication (listing id) and applicants (name, level, class) of the player's own listing. |