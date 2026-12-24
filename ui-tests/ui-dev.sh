#!/bin/sh
# Runs the editor's server for testing: the Release build, with the page served from the source folder (--ui-root),
# on port 7600 (or the next free one). Its log and process id go in .run/.
# Usage: sh ui-dev.sh restart <project folder or .ostw file>   |   sh ui-dev.sh stop
HERE=$(cd "$(dirname "$0")" && pwd)
FORK=$(dirname "$HERE")
BIN="$FORK/Deltinteger/Deltinteger/bin/Release/net8.0/Deltinteger"
UI="$FORK/Deltinteger/Deltinteger/UI"
RUN="$HERE/.run"
mkdir -p "$RUN"

stop() {
    if [ -f "$RUN/pid" ]; then
        kill "$(cat "$RUN/pid")" 2>/dev/null
        rm -f "$RUN/pid"
        sleep 0.5
    fi
}

case "$1" in
    stop) stop ;;
    restart|start)
        stop
        target="${2:-$PWD}"
        # Empty the log first: the server's own "> log" happens in the background, and until then the loop below
        # could read the last server's address.
        : > "$RUN/ui-server.log"
        DOTNET_ROOT="$HOME/.dotnet" nohup "$BIN" --ui "$target" --no-browser --port 7600 --ui-root "$UI" > "$RUN/ui-server.log" 2>&1 &
        echo $! > "$RUN/pid"
        for i in $(seq 1 80); do grep -q "http://127.0.0.1:" "$RUN/ui-server.log" 2>/dev/null && break; sleep 0.25; done
        grep -o "http://127.0.0.1:[0-9]*/#[0-9a-f]*" "$RUN/ui-server.log" | head -1
        ;;
    *) echo "usage: sh ui-dev.sh restart <folder or file> | stop"; exit 1 ;;
esac
