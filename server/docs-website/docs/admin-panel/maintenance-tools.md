---
title: Maintenance Tools
---

# Maintenance Tools

The **Maintenance Tools** page (`/maintenance-tools`) gives administrators dry-run previews and audited cleanup actions:

1. **Inactive & empty accounts**: Finds player accounts whose last sign-in, or registration if none is known, is at least *N* days ago. An account which owns something in any season (characters, items, coins, Zen, VIP time and so on) is never listed as empty. Deleted accounts can be restored on the accounts page for 30 days.
2. **Duplicate items**: Every item has its own serial. The tool lists the items of this season which share a serial. You decide about each copy, or remove all marked copies with one button. Of each item one copy always stays: the oldest one, or one which the market, the escrow or another vault page holds. Copies which you allowed on the page **Duplicate items** aren't listed.
3. **Character experience fixer**: Finds characters of this season whose experience doesn't fit their level, and corrects it. A character at or above the level limit keeps its higher experience.
4. **Backup / restore link**: Direct link to `/server-control`, where you make and restore backups.

Every change asks first and then makes a backup of all databases. If the backup fails, nothing is changed. The accounts, items and characters of players who are online aren't touched. Every change is written to the admin audit log.
