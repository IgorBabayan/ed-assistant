#!/usr/bin/env python3
"""Writes plugin-catalog.json: the list Settings -> Plugins -> Available reads from the latest release.

    plugin-catalog.py <app-version> <entries.tsv> <dist-dir>

<entries.tsv> has one line per plugin: "<key>\t<package.zip>\t<msbuild -getProperty JSON>", where the JSON
holds Version, AssemblyTitle, Description and EdPluginPlatforms. The packages must already be in <dist-dir>;
their size and SHA-256 go into the catalog, and the release job signs the catalog like every other asset,
so the app can trust each package through the catalog's signature.
"""
import hashlib
import json
import os
import sys


def main() -> int:
    if len(sys.argv) != 4:
        print(__doc__, file=sys.stderr)
        return 2

    app_version, entries_path, dist = sys.argv[1:4]
    plugins = []

    with open(entries_path, encoding="utf-8") as entries:
        for line in entries:
            line = line.rstrip("\n")
            if not line:
                continue

            key, package, meta = line.split("\t", 2)
            props = json.loads(meta)["Properties"]

            sha256 = hashlib.sha256()
            size = 0
            with open(os.path.join(dist, package), "rb") as data:
                for chunk in iter(lambda: data.read(1 << 20), b""):
                    sha256.update(chunk)
                    size += len(chunk)

            platforms = [p.strip().lower() for p in (props.get("EdPluginPlatforms") or "").split(";") if p.strip()]
            plugins.append({
                "id": key,
                "name": props.get("AssemblyTitle") or key,
                "description": props.get("Description") or None,
                # The plugin's own version: the app compares it with the installed assembly's
                "version": props["Version"],
                "platforms": platforms or None,
                "package": package,
                "size": size,
                "sha256": sha256.hexdigest(),
            })

    plugins.sort(key=lambda p: p["id"].lower())
    with open(os.path.join(dist, "plugin-catalog.json"), "w", encoding="utf-8") as out:
        json.dump({"schemaVersion": 1, "appVersion": app_version, "plugins": plugins}, out, indent=2)
        out.write("\n")

    print(f"plugin-catalog.json: {len(plugins)} plugin(s)")
    return 0


if __name__ == "__main__":
    sys.exit(main())
