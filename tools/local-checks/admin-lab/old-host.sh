# live2.sh <name>: a 1.0.7 host with a character in every season, then the joined package over it
set -e
L=$LAB_TOOLS; O=$LAB_ROOT/live/HNMO; T=$LAB_ROOT/$1; R=$T/HNMO
[ -e "$T" ] && { echo "$T exists"; exit 1; }
mkdir -p $R/Data $R/Data_S9
for x in $(ls $O | grep -v '^Data\|^save$'); do cp -a $O/$x $R/; done
mount --bind "$LAB_USER_HOME/run one/HNMO/Data" $R/Data
mount --bind $LAB_USER_HOME/l107/HNMO/Data_S9 $R/Data_S9
cp -a $LAB_USER_HOME/old4 $R/save; chown hnmo $T $R; chown -R hnmo $R/save
B=$R/postgres/linux-x64/bin; export PGPASSWORD=${LAB_DB_PASSWORD:?}; C="-h 127.0.0.1 -p 55432 -U postgres"
runuser -u hnmo -- $B/pg_ctl start -D $R/save/database -o "-p 55432 -k /tmp" -w -l $LAB_USER_HOME/mark.log >/dev/null
$B/psql $C -qc 'create database hnmo_classic'; $B/pg_restore $C -d hnmo_classic $LAB_USER_HOME/classic.dump 2>&1 | tail -2
for d in hnmo hnmo_s9 hnmo_arena hnmo_classic; do $B/psql $C -d $d -v ON_ERROR_STOP=1 -v h="$(cat $L/labhash)" -q -f $L/lab_account.sql; echo "$d: $($B/psql $C -d $d -Atc 'select count(*) from data."Character"') character, last migration $($B/psql $C -d $d -Atc 'select max("MigrationId") from "__EFMigrationsHistory"')"; done
runuser -u hnmo -- $B/pg_ctl stop -D $R/save/database -m fast -w >/dev/null; echo ready
