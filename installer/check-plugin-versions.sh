#!/usr/bin/env bash
# Fails when a plugin changed since the last release but its <Version> was not raised.
#
#     installer/check-plugin-versions.sh [base-ref]
#
# Installed plugins are only offered an update when the catalog has a higher version than the one
# installed: a plugin changed without a version bump is published under the old version, and nobody
# who already has it ever gets the change (Neural Text-to-Speech 1.1.0 and Spansh 1.0.0 shipped that way).
# base-ref defaults to the latest release tag (v*); needs the full history and tags (fetch-depth: 0).
set -euo pipefail

base="${1:-$(git tag --list 'v*' --sort=-v:refname | head -n 1)}"
if [ -z "$base" ]; then
  echo "No release tag found: nothing to compare with."
  exit 0
fi

version_of() {  # <ref> <csproj>: the <Version> of the project at ref, empty when it didn't exist
  git show "$1:$2" 2>/dev/null | grep -oP '(?<=<Version>)[^<]+' | head -n 1 || true
}

failed=0
shopt -s nullglob
for csproj in Plugins/*/*.csproj; do
  dir=$(dirname "$csproj")
  name=$(basename "$dir")
  released=$(version_of "$base" "$csproj")
  current=$(version_of HEAD "$csproj")

  # New since the release: whatever version it has is the first one
  [ -n "$released" ] || continue

  if git diff --quiet "$base" HEAD -- "$dir"; then
    continue
  fi

  # sort -V: the higher of the two comes last
  highest=$(printf '%s\n%s\n' "$released" "$current" | sort -V | tail -n 1)
  if [ "$current" = "$released" ] || [ "$highest" != "$current" ]; then
    echo "::error file=$csproj::$name changed since $base but its version is still $current (released: $released). Raise <Version> so installed copies are offered the update."
    failed=1
  else
    echo "$name: $released -> $current"
  fi
done

exit $failed
