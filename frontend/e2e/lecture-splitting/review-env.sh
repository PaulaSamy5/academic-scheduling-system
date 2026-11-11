#!/bin/bash
# Builds an ISOLATED review environment for the Lecture Splitting UI suite. LOCAL ONLY.
#   1. creates (or recreates) the database <dev database>_lsreview from a read-only dump of your local dev database,
#   2. removes any lecture splits from the COPY (so every run starts clean) and adds five Business Level 1 groups (A-E) to academic year 2 (so the Business-vs-BT scenario has groups),
#   3. starts a SECOND API process on http://localhost:5189 against that copy (your own API and database are not touched).
# Needs: PostgreSQL 17 client tools, the dev user-secret ConnectionStrings:Default (Host=localhost), and a built frontend (npm run build).
# Usage: bash review-env.sh [PSQL_DIR]     then:  npm i && npm test
set -e
PGBIN="${1:-/c/Program Files/PostgreSQL/17/bin}"
ROOT="$(cd "$(dirname "$0")/../../.." && pwd)"
API="$ROOT/backend/src/CourseScheduling.Api"
cd "$API"
SECRET=$(dotnet user-secrets list | grep "^ConnectionStrings:Default" | sed 's/^ConnectionStrings:Default = //')
case "$SECRET" in Host=localhost\;*) ;; *) echo "Refusing: the dev connection is not on this machine."; exit 1;; esac
export PGPASSWORD=$(echo "$SECRET" | sed -E 's/.*Password=([^;]*).*/\1/')
SRC=$(echo "$SECRET" | sed -E 's/.*Database=([^;]*).*/\1/')
REVIEW="${SRC}_lsreview"
CS=$(echo "$SECRET" | sed "s/Database=$SRC;/Database=$REVIEW;/")
PID=$(netstat -ano | grep -E "127.0.0.1:5189 .*LISTENING|\[::1\]:5189 .*LISTENING" | awk '{print $5}' | head -1)
if [ -n "$PID" ]; then taskkill //PID "$PID" //F >/dev/null 2>&1 || true; sleep 1; fi
"$PGBIN/psql.exe" -h localhost -U postgres -d postgres -q -c "DROP DATABASE IF EXISTS $REVIEW WITH (FORCE)" -c "CREATE DATABASE $REVIEW"
"$PGBIN/pg_dump.exe" -h localhost -U postgres -d "$SRC" --no-owner --no-privileges | "$PGBIN/psql.exe" -h localhost -U postgres -d "$REVIEW" -q -v ON_ERROR_STOP=1 >/dev/null
"$PGBIN/psql.exe" -h localhost -U postgres -d "$REVIEW" -q -c "insert into groups (academic_year_id, name, program_id, level, is_archived) select 2, n, 1, 1, false from unnest(array['A','B','C','D','E']) as n"
# Start the REVIEW copy with no lecture splits (your own dev database keeps whatever you saved there): unlink sessions, drop plans.
"$PGBIN/psql.exe" -h localhost -U postgres -d "$REVIEW" -q -c "update sessions set lecture_batch_id = null" -c "delete from lecture_split_plans"
OUT="${TMPDIR:-/tmp}/lsreview-artifacts"
dotnet build "$API" --artifacts-path "$OUT" -v q >/dev/null
(ASPNETCORE_ENVIRONMENT=Development ASPNETCORE_URLS=http://localhost:5189 ASPNETCORE_CONTENTROOT="$API" \
  ConnectionStrings__Default="$CS" Database__MigrateOnStartup=false Auth__LoginAttemptsPerFiveMinutes=10000 \
  nohup dotnet "$OUT/bin/CourseScheduling.Api/debug/CourseScheduling.Api.dll" > "$OUT/api.log" 2>&1 &)
for i in $(seq 1 40); do curl -s -o /dev/null http://localhost:5189/healthz && break; sleep 1; done
echo "Review API on http://localhost:5189 using database $REVIEW. Stop it by ending the process that listens on port 5189."
