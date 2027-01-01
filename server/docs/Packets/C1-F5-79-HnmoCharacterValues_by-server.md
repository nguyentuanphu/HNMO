# C1 F5 79 - HnmoCharacterValues (by server)

## Is sent when

After HnmoCharacterValuesRequest (F5 78).

## Causes the following actions on the client side

The character window shows the values the server fights with instead of its own calculation.

## Structure

| Index | Length | Data Type | Value | Description |
|-------|--------|-----------|-------|-------------|
| 0 | 1 |   Byte   | 0xC1  | [Packet type](PacketTypes.md) |
| 1 | 1 |    Byte   |   56   | Packet header - length of the packet |
| 2 | 1 |    Byte   | 0xF5  | Packet header - packet type identifier |
| 3 | 1 |    Byte   | 0x79  | Packet header - sub packet type identifier |
| 4 | 4 | IntegerLittleEndian |  | MinimumPhysicalDamage; The lowest physical damage before the enemy's defense. |
| 8 | 4 | IntegerLittleEndian |  | MaximumPhysicalDamage; The highest physical damage before the enemy's defense. |
| 12 | 4 | IntegerLittleEndian |  | MinimumWizardryDamage; The lowest wizardry damage without a skill and without the rise of the staff. |
| 16 | 4 | IntegerLittleEndian |  | MaximumWizardryDamage; The highest wizardry damage without a skill and without the rise of the staff. |
| 20 | 4 | IntegerLittleEndian |  | MinimumCurseDamage; The lowest curse damage without a skill and without the rise of the book. |
| 24 | 4 | IntegerLittleEndian |  | MaximumCurseDamage; The highest curse damage without a skill and without the rise of the book. |
| 28 | 4 | IntegerLittleEndian |  | AttackRate; The attack rate against monsters. |
| 32 | 4 | IntegerLittleEndian |  | AttackRatePvp; The attack rate against players. |
| 36 | 4 | IntegerLittleEndian |  | Defense; The defense on the scale of the character window, which is twice the defense which counts in a hit. |
| 40 | 4 | IntegerLittleEndian |  | DefenseRate; The defense rate against monsters. |
| 44 | 4 | IntegerLittleEndian |  | DefenseRatePvp; The defense rate against players. |
| 48 | 8 | LongLittleEndian |  | MonsterKills; Total monsters killed by the character in this season, or -1 when the kill counter is disabled. |