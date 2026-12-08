#!/bin/sh
# Copies the OSTW library (https://github.com/WallerTrevor/OSTW-library) into the compiler's Modules folder,
# so every script can use it with:   import "!OSTW library/library.ostw";
#
# usage:  sh update-ostw-library.sh [library clone] [commit]
#   library clone   a git clone of OSTW-library (default: an "OSTW library" folder next to this repository)
#   commit          which commit to copy (default: HEAD). Uncommitted edits in the clone are never copied.
#
# The library's examples, tools and tests stay out of the compiler; everything else is copied as is.
set -e

repository_root="$(cd "$(dirname "$0")" && pwd)"
library_clone="${1:-$repository_root/../OSTW library}"
library_commit="${2:-HEAD}"
bundle_folder="$repository_root/Deltinteger/Deltinteger/Modules/OSTW library"

full_commit="$(git -C "$library_clone" rev-parse --verify "$library_commit^{commit}")"

rm -rf "$bundle_folder"
mkdir -p "$bundle_folder"
git -C "$library_clone" archive "$full_commit" -- . \
    ':(exclude)examples' ':(exclude)tools' ':(exclude)tests' ':(exclude).gitignore' ':(exclude)*.py' \
    | tar -x -C "$bundle_folder"

commit_date="$(git -C "$library_clone" show -s --format=%cs "$full_commit")"
printf 'OSTW library commit %s (%s), from https://github.com/WallerTrevor/OSTW-library\nUpdate it with: sh update-ostw-library.sh\n' \
    "$full_commit" "$commit_date" > "$bundle_folder/BUNDLED_VERSION.txt"

echo "Bundled OSTW library $full_commit ($commit_date): $(find "$bundle_folder" -name '*.ostw' | wc -l) .ostw files"
