#!/usr/bin/env bash
# stage2.sh <char> <pendant:yes|no> : offline char -> Lorencia (map 0), 500000 zen, pendant slot 9 yes/no
export PGPASSWORD=$(cat /home/hnmo/k2/save/db-password.txt); P="/usr/lib/postgresql/16/bin/psql -h 127.0.0.1 -p 55640 -U postgres -d hnmo -At"
ch=$1; pend=$2
$P -c "update data.\"Character\" set \"CurrentMapId\"=(select \"Id\" from config.\"GameMapDefinition\" where \"Number\"=0), \"PositionX\"=135, \"PositionY\"=126 where \"Name\"='$ch'"
inv=$($P -c "select \"InventoryId\" from data.\"Character\" where \"Name\"='$ch'")
$P -c "update data.\"ItemStorage\" set \"Money\"=500000 where \"Id\"='$inv'"
$P -c "delete from data.\"Item\" where \"ItemStorageId\"='$inv' and \"ItemSlot\"=9"
if [ "$pend" = yes ]; then $P -c "insert into data.\"Item\"(\"Id\",\"ItemStorageId\",\"DefinitionId\",\"ItemSlot\",\"Durability\",\"Level\",\"HasSkill\",\"SocketCount\",\"PetExperience\",\"PentagramElement\") select gen_random_uuid(),'$inv',\"Id\",9,255,0,false,0,0,0 from config.\"ItemDefinition\" where \"Group\"=13 and \"Number\"=38"; fi
$P -c "select 'staged', c.\"Name\", gm.\"Number\", (select count(*) from data.\"Item\" i where i.\"ItemStorageId\"='$inv' and i.\"ItemSlot\"=9) pendant from data.\"Character\" c join config.\"GameMapDefinition\" gm on gm.\"Id\"=c.\"CurrentMapId\" where c.\"Name\"='$ch'"
