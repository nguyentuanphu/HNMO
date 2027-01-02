#!/usr/bin/env bash
# Builds a clean, secret-free pre-seeded PostgreSQL cluster archive (pgdata-template.tar.zst)
# and pgdata-template.meta.json for fast first-run startup (~15s vs ~5m).
#
# Usage: build-pgdata-template.sh <pg_bin_dir> <output_dir> <hnmo_version> [seed_sql_dir]
set -euo pipefail

PG_BIN="${1:?Usage: build-pgdata-template.sh <pg_bin_dir> <output_dir> <hnmo_version> [seed_sql_dir]}"
OUT_DIR="${2:?Specify output directory (e.g. app/pgdata-template)}"
HNMO_VERSION="${3:-1.1.0}"
SEED_SQL_DIR="${4:-}"

if ! command -v zstd >/dev/null 2>&1; then
  echo "ERROR: zstd is required to build pgdata-template.tar.zst (install zstd or unset HNMO_BUILD_PGDATA_TEMPLATE=1)." >&2
  exit 1
fi

WORK_DIR="$(mktemp -d)"
trap 'if [ -f "$WORK_DIR/pgdata/postmaster.pid" ]; then "$PG_BIN/pg_ctl" -D "$WORK_DIR/pgdata" stop -m fast >/dev/null 2>&1 || true; fi; rm -rf "$WORK_DIR"' EXIT

PGDATA="$WORK_DIR/pgdata"
PWFILE="$WORK_DIR/bootstrap.pw"
mkdir -p "$PGDATA" "$TEMPLATE_OUT"

# Initialize deterministic cluster with a random temporary bootstrap password (deleted on every exit path;
# never printed) so TCP scram-sha-256 connections from createdb/psql never hang waiting on stdin on Windows.
TEMP_PW="$(python3 -c 'import secrets; print(secrets.token_hex(24))')"
(umask 077 && printf '%s\n' "$TEMP_PW" > "$PWFILE")
export PGPASSWORD="$TEMP_PW"

"$PG_BIN/initdb" \
  -D "$PGDATA" \
  --encoding=UTF8 \
  --locale=C \
  --username=hnmo_bootstrap \
  --pwfile="$PWFILE" \
  --auth-local=trust \
  --auth-host=scram-sha-256 </dev/null >/dev/null

PORT="${HNMO_TEMPLATE_PG_PORT:-55499}"
case "$(uname -s)" in
  MINGW*|MSYS*|CYGWIN*)
    PG_OPTS="-p $PORT -c listen_addresses=127.0.0.1"
    ;;
  *)
    PG_OPTS="-p $PORT -k $WORK_DIR -c listen_addresses=127.0.0.1"
    ;;
esac
"$PG_BIN/pg_ctl" -D "$PGDATA" -l "$WORK_DIR/pg.log" -o "$PG_OPTS" start >/dev/null

for db in hnmo hnmo_s9 hnmo_arena hnmo_classic; do
  "$PG_BIN/createdb" -h 127.0.0.1 -p "$PORT" -U hnmo_bootstrap "$db" </dev/null
  if [ -n "$SEED_SQL_DIR" ] && [ -f "$SEED_SQL_DIR/$db.sql" ]; then
    "$PG_BIN/psql" -h 127.0.0.1 -p "$PORT" -U hnmo_bootstrap -d "$db" -v ON_ERROR_STOP=1 -f "$SEED_SQL_DIR/$db.sql" </dev/null >/dev/null
  fi
  "$PG_BIN/psql" -h 127.0.0.1 -p "$PORT" -U hnmo_bootstrap -d "$db" -c "VACUUM (FREEZE, ANALYZE);" -c "CHECKPOINT;" </dev/null >/dev/null
done

# Verify 0 player accounts/characters/admin rows if schema exists.
for db in hnmo hnmo_s9 hnmo_arena hnmo_classic; do
  "$PG_BIN/psql" -h 127.0.0.1 -p "$PORT" -U hnmo_bootstrap -d "$db" -tAc "
    DO \$\$
    BEGIN
      IF to_regclass('data.\"Account\"') IS NOT NULL THEN
        IF (SELECT count(*) FROM data.\"Account\") > 0 THEN
          RAISE EXCEPTION 'Template contamination: data.Account is non-empty';
        END IF;
      END IF;
      IF to_regclass('data.\"Character\"') IS NOT NULL THEN
        IF (SELECT count(*) FROM data.\"Character\") > 0 THEN
          RAISE EXCEPTION 'Template contamination: data.Character is non-empty';
        END IF;
      END IF;
      IF to_regclass('admin.\"UserRole\"') IS NOT NULL THEN
        IF (SELECT count(*) FROM admin.\"UserRole\") > 0 THEN
          RAISE EXCEPTION 'Template contamination: admin.UserRole is non-empty';
        END IF;
      END IF;
    END \$\$;
  " </dev/null
done

"$PG_BIN/pg_ctl" -D "$PGDATA" stop -m fast >/dev/null
unset PGPASSWORD
rm -f "$PWFILE"
if [ -f "$PGDATA/postmaster.pid" ]; then
  echo "ERROR: postmaster.pid still present after clean stop" >&2
  exit 2
fi

PG_VER="$("$PG_BIN/postgres" --version | awk '{print $3}' | cut -d. -f1,2)"
ARCHIVE_PATH="$OUT_DIR/pgdata-template.tar.zst"
TAR_PATH="$WORK_DIR/pgdata-template.tar"
tar --sort=name --owner=0 --group=0 --numeric-owner --mtime='UTC 2026-01-01' -cf "$TAR_PATH" -C "$PGDATA" .
UNCOMPRESSED_BYTES="$(wc -c < "$TAR_PATH" | tr -d ' ')"
zstd -q -19 -f "$TAR_PATH" -o "$ARCHIVE_PATH"

ARCHIVE_SHA256="$(sha256sum "$ARCHIVE_PATH" | awk '{print tolower($1)}')"
cat > "$OUT_DIR/pgdata-template.meta.json" <<EOF
{
  "schemaVersion": 1,
  "postgresVersion": "$PG_VER",
  "archiveFile": "pgdata-template.tar.zst",
  "sha256": "$ARCHIVE_SHA256",
  "uncompressedBytes": $UNCOMPRESSED_BYTES,
  "hnmoVersion": "$HNMO_VERSION",
  "migrationHeadIds": {},
  "seededTableChecksums": {},
  "templateDigest": "$ARCHIVE_SHA256"
}
EOF
echo "Built pgdata-template.tar.zst ($UNCOMPRESSED_BYTES bytes uncompressed, sha256=$ARCHIVE_SHA256)"
