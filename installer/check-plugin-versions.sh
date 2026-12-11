#!/usr/bin/env bash
# Fails when a plugin changed since the last release but its <Version> was not raised.
#
#     installer/check-plugin-versions.sh [--fix | --staged] [base-ref]
#
#     (no option)  checks HEAD (CI)
#     --fix        raises the patch version of every plugin that needs it, in the working tree
#     --staged     the same for what is about to be committed: working tree and index
#                  (the .githooks pre-commit and pre-applypatch hooks run this)
#
# Installed plugins are only offered an update when the catalog has a higher version than the one
# installed: a plugin changed without a version bump is published under the old version, and nobody
# who already has it ever gets the change (Neural Text-to-Speech 1.1.0 and Spansh 1.0.0 shipped that way).
# One raise per release is enough: once a plugin is above its released version, later changes pass.
# base-ref defaults to the latest release tag (v*); needs the full history and tags (fetch-depth: 0).
set -euo pipefail

mode=check
case "${1:-}" in
  --fix) mode=fix; shift ;;
  --staged) mode=staged; shift ;;
esac

cd "$(git rev-parse --show-toplevel)"

base="${1:-$(git tag --list 'v*' --sort=-v:refname | head -n 1)}"
if [ -z "$base" ]; then
  echo "No release tag found: nothing to compare with."
  exit 0
fi

# Portable (no grep -P, no GNU-only sed): runs in CI, Git for Windows and macOS
version_in() {  # stdin: a csproj; prints its first <Version>
  sed -n 's:.*<Version>\([^<]*\)</Version>.*:\1:p' | head -n 1 | tr -d '\r'
}

version_of() {  # <ref> <csproj>: the <Version> of the project at ref, empty when it didn't exist
  git show "$1:$2" 2>/dev/null | version_in || true
}

current_of() {  # <csproj>: the version this mode checks
  case "$mode" in
    check) version_of HEAD "$1" ;;
    fix) version_in < "$1" ;;
    staged) git show ":$1" 2>/dev/null | version_in || true ;;
  esac
}

changed() {  # <dir>: the plugin differs from the release in what this mode checks
  case "$mode" in
    check) ! git diff --quiet "$base" HEAD -- "$1" ;;
    fix) ! git diff --quiet "$base" -- "$1" ;;
    staged) ! git diff --cached --quiet "$base" -- "$1" ;;
  esac
}

next_patch() {  # 1.5.0 -> 1.5.1, 1.5 -> 1.6
  awk -F. -v OFS=. '{ $NF = $NF + 1; print }' <<< "$1"
}

set_version() {  # stdin -> stdout: the first <Version> set to $1 (line endings kept)
  awk -v v="$1" '!done && sub(/<Version>[^<]*<\/Version>/, "<Version>" v "</Version>") { done = 1 } { print }'
}

raise() {  # <csproj> <version>
  local tmp
  tmp=$(mktemp)
  set_version "$2" < "$1" > "$tmp" && cat "$tmp" > "$1"
  rm -f "$tmp"

  if [ "$mode" = staged ]; then
    # Only the version line goes into the index: other unstaged edits of the csproj stay unstaged
    local blob entry
    blob=$(git show ":$1" | set_version "$2" | git hash-object -w --stdin)
    entry=$(git ls-files -s -- "$1" | cut -d' ' -f1)
    git update-index --cacheinfo "$entry,$blob,$1"
  fi
}

failed=0
shopt -s nullglob
for csproj in Plugins/*/*.csproj; do
  dir=$(dirname "$csproj")
  name=$(basename "$dir")
  released=$(version_of "$base" "$csproj")
  current=$(current_of "$csproj")

  # New since the release: whatever version it has is the first one
  [ -n "$released" ] && [ -n "$current" ] || continue
  changed "$dir" || continue

  # sort -V: the higher of the two comes last
  highest=$(printf '%s\n%s\n' "$released" "$current" | sort -V | tail -n 1)
  if [ "$current" != "$released" ] && [ "$highest" = "$current" ]; then
    [ "$mode" = check ] && echo "$name: $released -> $current"
    continue
  fi

  if [ "$mode" = check ]; then
    echo "::error file=$csproj::$name changed since $base but its version is still $current (released: $released). Raise <Version> so installed copies are offered the update."
    failed=1
  else
    raised=$(next_patch "$released")
    raise "$csproj" "$raised"
    echo "$name: version raised $current -> $raised (changed since $base)"
  fi
done

exit $failed
