# Tables of the default data

Each version of the game has a folder with one file for each class of the configuration, such as `ItemDefinition.json`.
There are no rows in this project yet.

```json
{
"columns": ["Id", "Description", "ItemSlots"],
"rows": [
["00000086-0007-0000-0000-000000000000", "Hands||vi=Hai tay", [0, 1]]
]
}
```

- **Files:** one for each class which can be reached from `GameConfiguration`, also if it has no rows. The file has the
  name of the class.
- **Columns:** all properties which are stored, by their names; `Id` is the identifier. The order doesn't matter, but none
  may be missing or unknown.
- **Values:** numbers, `true`/`false`, texts, enumerations by name (`"A, B"` for several), times as `"d.hh:mm:ss.fffffff"`,
  bytes as Base64. Texts in several languages have the form `English||vi=Vietnamese`.
- **`ConstantValue`:** `{"Value": 1.5, "AggregateType": "AddRaw"}`.
- **References:** the identifier of the other row or `null`. Lists have the identifiers of all their rows, `[]` if empty.
- **Owner:** each row belongs to exactly one other row, up to `GameConfiguration`. A property which only points back to the
  owner has no column (`ExitGate.Map`, `MonsterSpawnArea.GameMap`, `ItemOfItemSet.ItemSetGroup`).
- **All columns:** [`COLUMNS.md`](COLUMNS.md) has each file with its columns and kinds of values.
- **Accounts for tests:** the same kind of files in the folder `accounts` of the version. They point to rows of the game by
  their identifiers. They have no passwords, addresses or letters: the password of a test account is its name. Without
  `accounts/Account.json` there are none.
- **Not in the tables:** global settings, servers, clients and settings of the plug-ins. This project makes them itself.

`GameTableWriter.Write` makes the files from a configuration, sorted by identifier, so that two versions can be compared.
`GameTableReader.Read` checks everything and reports all mistakes at once with file, row and column.
`GetTextsWithoutTranslation` lists the texts without Vietnamese.
