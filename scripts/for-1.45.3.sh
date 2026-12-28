#!/usr/bin/env bash
# Builds the mod for Beat Saber 1.45.3 from the same source: scripts/for-1.45.3.sh quest
# It works on a copy in quest/build/1.45.3 with that version's packages. Needs what build.sh needs, jq, and NDK 29 (NDK_29, or qpm finds it).
set -euo pipefail
cd "$(dirname "$0")/../$1"
to=build/1.45.3

mkdir -p "$to"
# The libraries stay from the last time, so only what changed is built again
git ls-files -z --cached --others --exclude-standard . | grep -zv '^qpm\|\.qmod$' | xargs -0 cp --parents -u -t "$to"

jq '{"beatsaber-hook": "^9.4.3", "scotland2": "^0.1.7", "bs-cordl": "4503.*", "paper2_scotland2": "^4.8.0", "custom-types": "^0.21.2", "sombrero": "^0.2.0", "config-utils": "^3.0.0", "bsml": "^0.6.8", "metacore": "^2.0.6"} as $new
  | .workspace.ndk = "^29.0.14206865"
  | .dependencies |= with_entries(if $new[.key] then .value.versionRange = $new[.key] else . end)
  | .dependencies += {"flamingo": {"versionRange": "^1.3.1", "qmod": "required"}, "metacore-bs": {"versionRange": "^1.0.1", "qmod": "required"}, "reflectcpp": {"versionRange": "^0.25.0", "qmod": "required"}}' qpm2.json > "$to/qpm2.new"
if ! cmp -s "$to/qpm2.new" "$to/qpm2.json"; then rm -rf "$to/extern" "$to/qpm2.shared.json" "$to/toolchain.json"; cp "$to/qpm2.new" "$to/qpm2.json"; fi
sed 's/"1\.40\.8_7379"/"1.45.3_30054"/' mod.template.json > "$to/mod.template.json"
grep -q 1.45.3_30054 "$to/mod.template.json"

if [ -n "${NDK_29:-}" ]; then echo -n "$NDK_29" > "$to/ndkpath.txt"; fi
(cd "$to" && qpm restore && qpm ndk resolve -d)
# MetaCore 2 moved what is about the game to a package of its own: found under the old names too
for header in "$to"/extern/includes/metacore-bs/shared/*.hpp; do
  name=$(basename "$header")
  [ -e "$to/extern/includes/metacore/shared/$name" ] || echo "#include \"metacore-bs/shared/$name\"" > "$to/extern/includes/metacore/shared/$name"
done
bash "$to/build.sh" -DBEAT_SABER_1_45_3=ON
(cd "$to" && qpm qmod zip --skip_build)
for file in "$to"/*.qmod; do
  name=$(basename "$file" .qmod)-1.45.3.qmod
  mv "$file" "$name"
  echo "Built $(pwd)/$name"
done
