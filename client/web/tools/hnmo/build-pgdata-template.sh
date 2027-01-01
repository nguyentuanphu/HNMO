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

WORK_DIR="$(mktemp -d)"
IS_WIN=0
case "$(uname -s)" in
  MINGW*|MSYS*|CYGWIN*) IS_WIN=1 ;;
esac
PG_WORK="$WORK_DIR"
if [ "$IS_WIN" = 1 ] && command -v cygpath >/dev/null 2>&1; then
  PG_WORK="$(cygpath -m "$WORK_DIR")"
fi
trap 'if [ -f "$WORK_DIR/pgdata/postmaster.pid" ]; then "$PG_BIN/pg_ctl" -D "$PG_WORK/pgdata" stop -m fast >/dev/null 2>&1 || true; fi; rm -rf "$WORK_DIR"' EXIT

PGDATA="$WORK_DIR/pgdata"
PGDATA_NATIVE="$PG_WORK/pgdata"
mkdir -p "$PGDATA" "$OUT_DIR"

# Initialize deterministic cluster with temporary bootstrap role (runtime replaces with fresh CSPRNG secret).
"$PG_BIN/initdb" \
  -D "$PGDATA_NATIVE" \
  --encoding=UTF8 \
  --locale=C \
  --username=hnmo_bootstrap \
  --auth-local=trust \
  --auth-host=scram-sha-256 >/dev/null

if [ "$IS_WIN" = 1 ]; then
  printf 'host\tall\tall\t127.0.0.1/32\ttrust\nhost\tall\tall\t::1/128\ttrust\n' > "$PGDATA/pg_hba.conf"
fi

PORT="${HNMO_TEMPLATE_PG_PORT:-55499}"
PG_OPTS="-p $PORT -c listen_addresses=127.0.0.1"
if [ "$IS_WIN" = 0 ]; then
  PG_OPTS="$PG_OPTS -k $PG_WORK"
fi
"$PG_BIN/pg_ctl" -D "$PGDATA_NATIVE" -l "$PG_WORK/pg.log" -o "$PG_OPTS" start >/dev/null 2>&1

for db in hnmo hnmo_s9 hnmo_arena hnmo_classic; do
  "$PG_BIN/createdb" -h 127.0.0.1 -p "$PORT" -U hnmo_bootstrap "$db"
  if [ -n "$SEED_SQL_DIR" ] && [ -f "$SEED_SQL_DIR/$db.sql" ]; then
    "$PG_BIN/psql" -h 127.0.0.1 -p "$PORT" -U hnmo_bootstrap -d "$db" -v ON_ERROR_STOP=1 -f "$SEED_SQL_DIR/$db.sql" >/dev/null
  fi
  "$PG_BIN/psql" -h 127.0.0.1 -p "$PORT" -U hnmo_bootstrap -d "$db" -c "VACUUM (FREEZE, ANALYZE);" >/dev/null
  "$PG_BIN/psql" -h 127.0.0.1 -p "$PORT" -U hnmo_bootstrap -d "$db" -c "CHECKPOINT;" >/dev/null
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
  "
done

"$PG_BIN/pg_ctl" -D "$PGDATA_NATIVE" stop -m fast >/dev/null
if [ "$IS_WIN" = 1 ]; then
  printf 'host\tall\tall\t127.0.0.1/32\tscram-sha-256\nhost\tall\tall\t::1/128\tscram-sha-256\n' > "$PGDATA/pg_hba.conf"
fi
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
