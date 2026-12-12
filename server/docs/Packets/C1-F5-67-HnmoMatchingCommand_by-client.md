# C1 F5 67 - HnmoMatchingCommand (by client)

## Is sent when

Sent by the client's Party / Guild Matching window: search, post or remove a listing, ask to join, answer an applicant, cancel an application.

## Causes the following actions on the server side

The server changes its in-memory listings (they are removed when the poster logs out and when the server restarts) and answers with HnmoMatchingState (F5 68). Players affected by the change get HnmoMatchingNotice (F5 69).

## Structure

| Index | Length | Data Type | Value | Description |
|-------|--------|-----------|-------|-------------|
| 0 | 1 |   Byte   | 0xC1  | [Packet type](PacketTypes.md) |
| 1 | 1 |    Byte   |      | Packet header - length of the packet |
| 2 | 1 |    Byte   | 0xF5  | Packet header - packet type identifier |
| 3 | 1 |    Byte   | 0x67  | Packet header - sub packet type identifier |
| 4 |  | String |  | Json; Plain-ASCII JSON, at most 250 bytes: action (list, post, remove, join, cancel, applicants, accept, reject), kind (party or guild), and per action q (search text), title (at most 40 characters), minLevel, maxLevel, id (listing id) or name (applicant). |