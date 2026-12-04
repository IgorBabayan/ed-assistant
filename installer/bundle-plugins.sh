#!/usr/bin/env bash
# Publishes the plugins that ship inside the app into <dest>/<Name>/.
#
#     installer/bundle-plugins.sh <dest>
#
# A plugin ships with the app when its project sets <EdPluginBundled>true</EdPluginBundled>
# (Explorer and Market Connector). The app copies them into the user's plugins folder on first start
# (see BundledPlugins); every other plugin is only offered for download (plugin-catalog.json).
# Plugins are framework-dependent and RID-less, so one build serves every platform.
set -euo pipefail

if [ $# -ne 1 ]; then
  echo "usage: $0 <dest>" >&2
  exit 2
fi

dest="$1"
mkdir -p "$dest"
shopt -s nullglob

count=0
for csproj in Plugins/*/*.csproj; do
  # One property: printed as a bare value (CR stripped for Git Bash on Windows)
  bundled=$(dotnet msbuild "$csproj" -getProperty:EdPluginBundled | tr -d '\r[:space:]')
  [ "$bundled" = "true" ] || continue

  name=$(basename "$csproj" .csproj)
  dotnet publish "$csproj" -c Release -o "$dest/$name"

  # The app only installs <dest>/<Name>/<Name>.dll
  if [ ! -f "$dest/$name/$name.dll" ]; then
    echo "::error::$dest/$name/$name.dll not found"
    exit 1
  fi

  echo "Bundled $name"
  count=$((count + 1))
done

if [ "$count" -eq 0 ]; then
  echo "::error::No bundled plugins found (EdPluginBundled in Plugins/*/*.csproj)"
  exit 1
fi
