#!/usr/bin/env bash
# Builds the playground into a folder of plain files: build.sh [output folder]
set -euo pipefail

here="$(cd "$(dirname "$0")" && pwd)"
out="${1:-$here/dist}"
work="$here/obj/publish"

export DOTNET_CLI_TELEMETRY_OPTOUT=1
rm -rf "$work"
dotnet publish "$here/Playground.csproj" -c Release -m:2 -o "$work" ${MIGRATE_DIR:+-p:MigrateDir="$MIGRATE_DIR/"}

mkdir -p "$out"
rm -rf "$out/runtime"
cp -r "$work/wwwroot/_framework" "$out/runtime"
cp "$here"/web/*.html "$here"/web/*.js "$out/"
node - "$here/web/snippets" > "$out/snippets.json" <<'JS'
const fs = require('fs'), path = require('path');
const [folder] = process.argv.slice(2);
const list = JSON.parse(fs.readFileSync(path.join(folder, 'snippets.json'), 'utf8'));
console.log(JSON.stringify(list.map(s => ({ id: s.id, title: s.title, code: fs.readFileSync(path.join(folder, s.file), 'utf8') })), null, 2));
JS

chmod -R u=rwX,go=rX "$out"
odd="$(find "$out" -type f ! -name '*.js' ! -name '*.wasm' ! -name '*.json' ! -name '*.dat' ! -name '*.html')"
if [ -n "$odd" ]; then echo "unexpected files: $odd" >&2; exit 1; fi
echo "$out: $(find "$out" -type f | wc -l) files, $(find "$out" -type f -printf '%s\n' | awk '{s+=$1} END {printf "%.1f MB", s/1e6}'), largest $(find "$out" -type f -printf '%s %f\n' | sort -rn | head -1)"
