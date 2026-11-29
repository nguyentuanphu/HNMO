#!/usr/bin/env bash
# restage.sh <pendant yes|no> : stop game server, stage test400Dk (Lorencia, zen, pendant, vitality 4000, full health), start it again
export PATH=/tmp/dn/dotnet:$PATH DOTNET_ROOT=/tmp/dn/dotnet HNMO_DEVELOPER_HUB=off HNMO_RC_ROOT=/home/hnmo/k2 HNMO_RC_SERVER_BIN=/tmp/k2/publish HNMO_RC_DB_PORT=55640 HNMO_RC_ADMIN_PORT=8195 HNMO_RC_CONNECT_PORT=44706 BASE_URL=http://127.0.0.1:8181
cd /tmp/k2; ./stack.sh stop-game s6
export PGPASSWORD=$(cat /home/hnmo/k2/save/db-password.txt); P="/usr/lib/postgresql/16/bin/psql -h 127.0.0.1 -p 55640 -U postgres -d hnmo -At"
V="update data.\"StatAttribute\" s set \"Value\"=VAL from config.\"AttributeDefinition\" d where d.\"Id\"=s.\"DefinitionId\" and s.\"CharacterId\"=(select \"Id\" from data.\"Character\" where \"Name\"='test400Dk') and d.\"Designation\"="
$P -c "${V//VAL/4000}'Base Vitality'" >/dev/null; $P -c "${V//VAL/60000}'Current Health'" >/dev/null
/tmp/k2/pw/stage2.sh test400Dk $1 | tail -1
# the game server runs as user hnmo; the stack's own start-game keeps the same settings
./stack.sh start-game s6
