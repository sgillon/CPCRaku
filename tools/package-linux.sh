#!/bin/sh
# Makes the Linux release archive, for tools/package.ps1 (run in WSL).
# The Windows drive shows every file as executable, so the folder is copied
# to Linux's own file system first, where the permissions can be set: the
# program executable, everything else plain.
#
# Usage: package-linux.sh <artifacts folder> <name>
#   Archives <artifacts folder>/<name> as <artifacts folder>/<name>.tar.gz.
set -eu
artifacts=$1
name=$2

work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
cp -r "$artifacts/$name" "$work/"
find "$work/$name" -type d -exec chmod 755 {} +
find "$work/$name" -type f -exec chmod 644 {} +
chmod 755 "$work/$name/CPCRaku"
tar -C "$work" --owner=0 --group=0 -czf "$artifacts/$name.tar.gz" "$name"
