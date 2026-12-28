#!/usr/bin/env bash
# Builds a mod for Beat Saber 1.40.6 from the same source: scripts/for-1.40.6.sh quest (or song-search).
# It works on a copy in <mod>/build/1.40.6 with the newest packages that exist for that version. Needs what build.sh needs, and jq.
set -euo pipefail
cd "$(dirname "$0")/../$1"
to=build/1.40.6

mkdir -p "$to"
# The libraries stay from the last time, so only what changed is built again
git ls-files -z --cached --others --exclude-standard . | grep -zv '^qpm\|\.qmod$' | xargs -0 cp --parents -u -t "$to"
[ -f ndkpath.txt ] && cp ndkpath.txt "$to/"

jq '{"bs-cordl": "=4006.0.0", "bsml": "=0.4.53", "songcore": "=1.1.22", "metacore": "=1.3.2", "custom-types": "=0.18.3"} as $old
  | .dependencies |= with_entries(if $old[.key] then .value.versionRange = $old[.key] else . end)
  | .dependencies.songcore = {"versionRange": "=1.1.22", "qmod": "required"}' qpm2.json > "$to/qpm2.new"
if ! cmp -s "$to/qpm2.new" "$to/qpm2.json"; then rm -rf "$to/extern" "$to/qpm2.shared.json" "$to/toolchain.json"; cp "$to/qpm2.new" "$to/qpm2.json"; fi
sed 's/"1\.40\.8_7379"/"1.40.6_6407"/' mod.template.json > "$to/mod.template.json"
grep -q 1.40.6_6407 "$to/mod.template.json"

(cd "$to" && [ -d extern/includes ] || qpm restore)
bash "$to/build.sh" -DBEAT_SABER_1_40_6=ON
# Built with exactly these versions, but a later fix of them is fine too
sed -i 's/"version": "=/"version": "^/' "$to/build/qmod/mod.json"
(cd "$to/build/qmod" && for file in ../../*.qmod; do zip -q -X "$file" mod.json; done)
for file in "$to"/*.qmod; do
  name=$(basename "$file" .qmod)-1.40.6.qmod
  mv "$file" "$name"
  echo "Built $(pwd)/$name"
done
