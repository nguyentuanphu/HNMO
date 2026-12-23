# live3.sh <name> <step...>: the joined package in a new folder without a save folder, then package-run.py <step>
O=$LAB_ROOT/live/HNMO; T=$LAB_ROOT/$1; R=$T/HNMO; shift
[ -e "$T" ] && { echo "$T exists"; exit 1; }
mkdir -p $R/Data; for x in $(ls $O | grep -v '^Data\|^save$'); do cp -a $O/$x $R/; done
mount --bind "$LAB_USER_HOME/run one/HNMO/Data" $R/Data; chown hnmo $T $R
[ "$1" = classic ] && { mkdir $R/save; echo '{"SeasonSixEnabled":false,"SeasonNineEnabled":false,"ArenaEnabled":false,"ClassicEnabled":true,"LauncherEnabled":true}' > $R/save/hnmo-settings.json; chown -R hnmo $R/save; }
python3 -I $LAB_TOOLS/package-run.py $R "$@"
