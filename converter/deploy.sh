#!/usr/bin/env bash
# Deploy the HighSaber converter as a user service. Builds VMF1's CPU codec at low priority.
# No packages are installed. Build and health-check steps are bounded so this cannot wait forever.
set -Eeuo pipefail

here="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
base="$HOME/.local/lib/highsaber-converter"
vmf1="${VMF1_DIR:-$base/vmf1}"
build_jobs="${VMF1_BUILD_JOBS:-2}"
build_timeout="${VMF1_BUILD_TIMEOUT:-900}"
service="highsaber-converter.service"

die() { printf 'ERROR: %s\n' "$*" >&2; exit 1; }
need() { command -v "$1" >/dev/null 2>&1 || die "Required command not found: $1"; }
run_bounded() {
  local seconds="$1"; shift
  timeout --foreground --kill-after=10s "${seconds}s" "$@"
}
for cmd in git cmake ninja nice install systemctl curl timeout; do need "$cmd"; done
[[ "$build_jobs" =~ ^[1-9][0-9]*$ ]] || die "VMF1_BUILD_JOBS must be a positive integer."
[[ "$build_timeout" =~ ^[1-9][0-9]*$ ]] || die "VMF1_BUILD_TIMEOUT must be a positive integer."

mkdir -p "$base/app/static"
install -m 0644 "$here/converter.py" "$base/app/"
compgen -G "$here/static/*" >/dev/null || die "No files found in $here/static."
install -m 0644 "$here"/static/* "$base/app/static/"

if [[ -d "$vmf1/.git" ]]; then
  printf 'Updating VMF1 checkout...\n'
  GIT_TERMINAL_PROMPT=0 run_bounded 180 git -C "$vmf1" pull --ff-only --no-edit
elif [[ ! -f "$vmf1/ancle/CMakeLists.txt" ]]; then
  printf 'Cloning VMF1...\n'
  mkdir -p "$(dirname "$vmf1")"
  [[ ! -e "$vmf1" ]] || die "$vmf1 exists but is not a usable VMF1 checkout; move it aside or set VMF1_DIR."
  GIT_TERMINAL_PROMPT=0 run_bounded 180 git clone --depth 1 https://github.com/trail-b1az3r/vmf1 "$vmf1"
fi

[[ -f "$vmf1/ancle/CMakeLists.txt" ]] || die "Missing $vmf1/ancle/CMakeLists.txt."
printf 'Configuring ANCLE (tests disabled)...\n'
run_bounded 180 nice -n 19 cmake -S "$vmf1/ancle" -B "$vmf1/ancle/build" -G Ninja \
  -DCMAKE_BUILD_TYPE=Release -DANCLE_BUILD_TESTS=OFF

printf 'Building ANCLE CLI and libancle.so (the vmf1 tool reads ANCLE through it)...\n'
run_bounded "$build_timeout" nice -n 19 ninja -C "$vmf1/ancle/build" -j "$build_jobs" ancle ancle_shared
[[ -x "$vmf1/ancle/build/ancle" ]] || die "ANCLE build completed but the CLI executable is missing."
[[ -e "$vmf1/ancle/build/libancle.so" ]] || die "ANCLE build completed but libancle.so is missing."

# ANLE is optional. Build it only when its own CMake project exists.
if [[ -f "$vmf1/anle/CMakeLists.txt" ]]; then
  printf 'Configuring ANLE...\n'
  run_bounded 180 nice -n 19 cmake -S "$vmf1/anle" -B "$vmf1/anle/build" -G Ninja -DCMAKE_BUILD_TYPE=Release
  printf 'Building ANLE...\n'
  run_bounded "$build_timeout" nice -n 19 ninja -C "$vmf1/anle/build" -j "$build_jobs"
fi

mkdir -p "$HOME/.config/systemd/user"
install -m 0644 "$here/highsaber-converter.service" "$HOME/.config/systemd/user/$service"
systemctl --user daemon-reload
systemctl --user enable "$service" >/dev/null
printf 'Restarting converter service...\n'
systemctl --user --no-block restart "$service"

# Wait at most 30 seconds for systemd to report the service active.
for _ in {1..30}; do
  if systemctl --user is-active --quiet "$service"; then
    break
  fi
  sleep 1
done
systemctl --user is-active --quiet "$service" || {
  systemctl --user --no-pager --full status "$service" || true
  journalctl --user -u "$service" -n 40 --no-pager || true
  die "Converter service did not become active within 30 seconds."
}

printf 'Checking converter API...\n'
curl --fail --silent --show-error --connect-timeout 2 --max-time 5 http://127.0.0.1:7495/health >/dev/null ||
  die "Service is active but its HTTP health check failed; inspect: journalctl --user -u $service."
curl --fail --silent --show-error --connect-timeout 2 --max-time 5 http://127.0.0.1:7495/api/info
printf '\nConverter deployed and healthy.\n'
