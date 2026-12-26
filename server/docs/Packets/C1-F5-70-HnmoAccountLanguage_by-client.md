# C1 F5 70 - HnmoAccountLanguage (by client)

## Is sent when

Sent by the web or desktop client after login (when the player has an explicit UI language) or when the player switches language in the UI.

## Causes the following actions on the server side

Updates the active session culture and persists the account message language across both the season database and shared account database.

## Structure

| Index | Length | Data Type | Value | Description |
|-------|--------|-----------|-------|-------------|
| 0 | 1 |   Byte   | 0xC1  | [Packet type](PacketTypes.md) |
| 1 | 1 |    Byte   |   12   | Packet header - length of the packet |
| 2 | 1 |    Byte   | 0xF5  | Packet header - packet type identifier |
| 3 | 1 |    Byte   | 0x70  | Packet header - sub packet type identifier |
| 4 | 8 | String |  | Language; Two-letter ISO language code or locale tag (for example "en" or "vi"). |