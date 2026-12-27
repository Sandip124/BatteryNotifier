#!/usr/bin/env bash
# Checks NotificationService.tla with TLC, and proves that each check can fail. Needs Java 11 or later.
set -euo pipefail
cd "$(dirname "$0")"

url=https://github.com/tlaplus/tlaplus/releases/download/v1.7.4/tla2tools.jar
sha256=936a262061c914694dfd669a543be24573c45d5aa0ff20a8b96b23d01e050e88
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

jar=${TLA2TOOLS_JAR:-$work/tla2tools.jar}
[[ -f $jar ]] || curl -sSfL --proto =https "$url" -o "$jar"
actual=$( (sha256sum "$jar" 2>/dev/null || shasum -a 256 "$jar") | cut -d' ' -f1)
[[ $actual == "$sha256" ]] || { echo "tla2tools.jar has the wrong checksum: $actual"; exit 1; }

# check NAME EXPECTED PAUSE_CLEARS FLUSH_ONE_STEP PROPERTY...
check() {
  local name=$1 expected=$2 dir="$work/$1"
  mkdir "$dir"
  cp NotificationService.tla "$dir/"
  {
    echo "SPECIFICATION Spec"
    echo "CONSTANTS Ids = {1, 2, 3, 4} Critical = {4} PauseClearsPending = $3 FlushIsOneStep = $4"
    echo "CHECK_DEADLOCK FALSE"
    printf '%s\n' "${@:5}"
  } > "$dir/NotificationService.cfg"

  (cd "$dir" && java -XX:+UseParallelGC -cp "$jar" tlc2.TLC -workers 2 NotificationService) > "$dir/log" 2>&1 || true
  if grep -qF "$expected" "$dir/log"; then
    echo "ok    $name: $(grep -E 'distinct states found' "$dir/log" | tail -1)"
  else
    echo "WRONG $name: expected \"$expected\""; cat "$dir/log"; exit 1
  fi
}

holds="Model checking completed. No error has been found."
check code            "$holds" TRUE TRUE "INVARIANTS TypeOK PausedMeansSilent" "PROPERTIES NothingIsStranded"
check old-pause       "Invariant PausedMeansSilent is violated" FALSE TRUE "INVARIANT PausedMeansSilent"
check old-flush       "Temporal properties were violated" TRUE FALSE "PROPERTY NothingIsStranded"
check reaches-queue   "Invariant NeverQueued is violated" TRUE TRUE "INVARIANT NeverQueued"
check reaches-paused  "Invariant NeverShownWhilePaused is violated" TRUE TRUE "INVARIANT NeverShownWhilePaused"
