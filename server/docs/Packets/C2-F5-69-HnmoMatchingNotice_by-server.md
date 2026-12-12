# C2 F5 69 - HnmoMatchingNotice (by server)

## Is sent when

Sent to a poster when someone applies to the listing, and to an applicant when the poster accepts or rejects, or the listing is removed.

## Causes the following actions on the client side

The client tells the player and refreshes the window when it is open.

## Structure

| Index | Length | Data Type | Value | Description |
|-------|--------|-----------|-------|-------------|
| 0 | 1 |   Byte   | 0xC2  | [Packet type](PacketTypes.md) |
| 1 | 2 |    Short   |      | Packet header - length of the packet |
| 3 | 1 |    Byte   | 0xF5  | Packet header - packet type identifier |
| 4 | 1 |    Byte   | 0x69  | Packet header - sub packet type identifier |
| 5 |  | String |  | Json; Plain-ASCII JSON: kind, event (applied, accepted, rejected, removed), name and message (in the player's language). |