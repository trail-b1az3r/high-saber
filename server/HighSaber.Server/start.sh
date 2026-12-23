#!/usr/bin/env bash
# Runs before every start of the service (ExecStartPre). Puts a version that waits in <folder>.next in place,
# and goes back to the one before if that version didn't get to run in three starts.
here=$(cd "$(dirname "$0")" && pwd) && cd "$here/.." || exit 0
name=$(basename "$here")
swap() {
  if [ -f "$name.next.ready" ]; then
    rm -rf "$name.old" && mv "$name" "$name.old" && mv "$name.next" "$name" && rm "$name.next.ready" && : > "$name.trying"
  elif [ -f "$name.trying" ] && [ "$(stat -c %s "$name.trying")" -ge 3 ] && [ -d "$name.old" ]; then
    echo "The new version doesn't start. Going back to the one before."
    rm -rf "$name.failed" && mv "$name" "$name.failed" && mv "$name.old" "$name" && rm "$name.trying"
  fi
  [ ! -f "$name.trying" ] || printf x >> "$name.trying"
  exit 0
}
swap
