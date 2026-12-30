#!/usr/bin/env bash
# Builds the mod for Beat Saber 1.47.0 from the same source: scripts/for-1.47.0.sh quest
# It works on a copy in quest/build/1.47.0. That version's packages are only there for QPM 2, so this needs qpm2 as well as what build.sh needs, jq, and NDK 30 (NDK_30, or qpm2 gets it).
set -euo pipefail
cd "$(dirname "$0")/../$1"
to=build/1.47.0
version=$(jq -r .version qpm.json)

# For the curl that is linked in: that of the other versions, as QPM 2 only has one that would be a mod of its own
[ -f extern/libs/libcurl.a ] || qpm restore

mkdir -p "$to"
# The libraries stay from the last time, so only what changed is built again
git ls-files -z --cached --others --exclude-standard . | grep -zv '^qpm\|\.qmod$' | xargs -0 cp --parents -u -t "$to"
# QPM 2 has the headers of packages without shared/ in their path
{ grep -rlZE '[a-z0-9-]+/shared/' "$to/src" "$to/include" "$to/CMakeLists.txt" || true; } | xargs -0r sed -i -E 's,((#include "|includes/)[a-z0-9-]+)/shared/,\1/,'
sed -e 's/"1\.40\.8_7379"/"${game_version}"/' -e 's/\${mod_name}/HighSaber/' -e 's/\${binary}/libhighsaber.so/' mod.template.json > "$to/mod.template.json"

jq -n --arg version "$version" '{configVersion: "2.0.0", id: "highsaber", version: $version, additionalData: {},
  workspace: {ndk: "^30.0.16248370", toolchainOut: "toolchain.json", cmake: true, outBinaries: ["build/libhighsaber.so"], scripts: {}},
  sharedDirectory: "shared", dependenciesDirectory: "extern",
  dependencies: (({"beatsaber-hook": "^10.1.0", "bs-cordl": "^4700.0.1", "paper2_scotland2": "^4.9.0", "custom-types": "^1.1.1", "conditional-dependencies": "^0.3.1", "config-utils": "^3.2.2", "bsml": "^0.7.1", "metacore": "^2.0.8", "metacore-bs": "^1.1.2", "flamingo": "^1.3.4", "reflectcpp": "^0.27.1"} | map_values({versionRange: .})
    | ."bs-cordl".qmod = "none") + {scotland2: {versionRange: "^0.2.0", qmod: "none"}}),
  devDependencies: {}, qmod: {id: "highsaber", template: "mod.template.json", output: "HighSaber.qmod", searchDirs: ["./build"], includeFiles: []}}' > "$to/qpm2.new"
if ! cmp -s "$to/qpm2.new" "$to/qpm2.json"; then rm -rf "$to/extern" "$to/qpm2.shared.json"; cp "$to/qpm2.new" "$to/qpm2.json"; fi
# Before restoring, which refuses any other NDK that this computer has set
if [ -n "${NDK_30:-}" ]; then echo -n "$NDK_30" > "$to/ndkpath.txt"; elif [ ! -f "$to/ndkpath.txt" ]; then (cd "$to" && qpm2 ndk resolve -d); fi
(cd "$to" && [ -d extern/includes ] || qpm2 restore)

mkdir -p "$to/curl/libcurl" "$to/include/metacore"
cp -uL extern/includes/libcurl/shared/*.h "$to/curl/libcurl/"
cp -uL extern/libs/libcurl.a "$to/curl/"
# MetaCore 2 moved what is about the game to a package of its own: found under the old names too
for header in "$to"/extern/includes/metacore-bs/*.hpp; do
  name=$(basename "$header")
  [ -e "$to/extern/includes/metacore/$name" ] || [ -e "$to/include/metacore/$name" ] || echo "#include \"metacore-bs/$name\"" > "$to/include/metacore/$name"
done

# QPM 2 doesn't write these for CMake
cat > "$to/qpm_defines.cmake" <<C
set(MOD_VERSION "$version")
set(MOD_ID "HighSaber")
set(COMPILE_ID "highsaber")
file(STRINGS "\${CMAKE_CURRENT_LIST_DIR}/ndkpath.txt" CMAKE_ANDROID_NDK)
set(ANDROID_PLATFORM 24)
set(ANDROID_ABI arm64-v8a)
set(ANDROID_STL c++_static)
set(ANDROID_USE_LEGACY_TOOLCHAIN_FILE OFF)
set(CMAKE_TOOLCHAIN_FILE \${CMAKE_ANDROID_NDK}/build/cmake/android.toolchain.cmake)
set(EXTERN_DIR \${CMAKE_CURRENT_SOURCE_DIR}/extern)
macro(recurse_files list filter)
    file(GLOB_RECURSE \${list} \${filter})
endmacro()
C
jq -r '"target_include_directories(${COMPILE_ID} PRIVATE curl)",
  "target_include_directories(${COMPILE_ID} SYSTEM PRIVATE extern/includes \(.compileOptions.includePaths + .compileOptions.systemIncludes | join(" ")))",
  "target_compile_options(${COMPILE_ID} PRIVATE \(.compileOptions.cppFlags | unique | map("$<$<COMPILE_LANGUAGE:CXX>:\(.)>") | join(" ")))",
  "target_link_libraries(${COMPILE_ID} PRIVATE \([.linkedBinaries[][] | "${CMAKE_CURRENT_SOURCE_DIR}/\(.)"] | join(" ")) ${CMAKE_CURRENT_SOURCE_DIR}/curl/libcurl.a)"' "$to/toolchain.json" > "$to/extern.new"
cmp -s "$to/extern.new" "$to/extern.cmake" || cp "$to/extern.new" "$to/extern.cmake"

cd "$to"
cmake -G Ninja -DCMAKE_BUILD_TYPE=RelWithDebInfo -DBEAT_SABER_1_47_0=ON -B build . > /dev/null
cmake --build build
rm -rf build/qmod ./*.qmod
mkdir -p build/qmod
qpm2 qmod manifest
mv mod.json build/qmod/
cp cover.png build/libhighsaber.so build/qmod/
(cd build/qmod && zip -q -X ../../../../HighSaber-1.47.0.qmod.new ./*)
cd ../..
mv HighSaber-1.47.0.qmod.new HighSaber-1.47.0.qmod
echo "Built $(pwd)/HighSaber-1.47.0.qmod"
