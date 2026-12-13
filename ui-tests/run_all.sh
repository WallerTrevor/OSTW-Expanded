#!/bin/sh
# Runs every browser suite in ui-tests/ one after another (each starts and stops the server), then the zombies
# regression on the scratch copy (made by compare_zombies.py), and prints each one's last line. Logs go to the scratch
# folder. Rebuild Release first (and stop the server: sh ui-dev.sh stop).
HERE=$(cd "$(dirname "$0")" && pwd)
SCRATCH="${UI_TEST_SCRATCH:-/tmp/claude-1000/s/663304478399/scratchpad}"
cd "$HERE" || exit 1
for suite in test_*.py; do
    printf '%s: ' "$suite"
    timeout 1200 python3 "$suite" > "$SCRATCH/suite-${suite%.py}.log" 2>&1
    tail -1 "$SCRATCH/suite-${suite%.py}.log"
done
printf 'regress_zombies.py: '
timeout 1800 python3 regress_zombies.py "$SCRATCH/zombies-copy" > "$SCRATCH/suite-regress.log" 2>&1
tail -1 "$SCRATCH/suite-regress.log"
sh ui-dev.sh stop
