#!/bin/sh
# Builds this fork's compiler for Linux into bin/linux-x64, for the VS Code extension on this machine to use.
#
# Usage: sh install-local.sh
#
# One-time VS Code setup: set "ostw.deltintegerPath" to the Deltinteger file this prints. After running this
# again, run "OSTW: Restart Language Server" from the command palette (or reload the window) to use the new build.
#
# The build is self-contained (it carries its own .NET runtime), so VS Code doesn't need .NET set up to run it.
# It goes to a new folder first and is then swapped in, because overwriting the files of a server that VS Code
# is running could crash it.
set -e

repo=$(cd "$(dirname "$0")" && pwd)
target="$repo/bin/linux-x64"

# The .NET SDK may be installed in ~/.dotnet instead of on the PATH.
if ! command -v dotnet > /dev/null 2>&1 && [ -x "$HOME/.dotnet/dotnet" ]; then
    export DOTNET_ROOT="$HOME/.dotnet"
    export PATH="$HOME/.dotnet:$PATH"
fi
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1

rm -rf "$target.new" "$target.old"
dotnet publish "$repo/Deltinteger/Deltinteger" --configuration Release --runtime linux-x64 --self-contained true \
    --output "$target.new"

if [ -d "$target" ]; then mv "$target" "$target.old"; fi
mv "$target.new" "$target"
# A running server keeps the old files open until it restarts, so they can be deleted now.
rm -rf "$target.old"

echo
echo "Built: $target/Deltinteger"
echo "VS Code setting \"ostw.deltintegerPath\" should be that path. Then run \"OSTW: Restart Language Server\"."
