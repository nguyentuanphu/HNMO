# Desktop client backlog (C++ client)

Owner rule (2026-12-02, [i129]): the desktop client pause (2026-11-28) is **lifted** for [i129] (one C++ client for Season 6.3 + Season 9, Windows + macOS). Keep this backlog list as the starting to-do list.

| Added | Item | Why | From |
|---|---|---|---|
| 2026-11-28 | SHOP button still shows when a season's cash shop is switched off (it must stay but open nothing, as on the web) | Cash shop on/off per season | PR 460 |
| 2026-12-23 | Show the text of the login notice packet (`HnmoBanNotice`, C2 F5 29: `messageEn`/`messageVi`) before the login result's own text, as the web client does | The desktop only says "Server is busy right now" when another HNMO folder of the computer has the seat | 1.0.9 folder change |
| 2026-12-30 | Cash shop: show only the packages and options which are in the server's price list (`CashShopPricesExtended`; an empty list = nothing for sale), as `ServerShopPrices.sells` of the web game does | A package which the host took off sale still shows and can only be refused | cash shop completeness, 1.1.0 |
