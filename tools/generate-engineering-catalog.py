#!/usr/bin/env python3
"""Generates the ship engineering data of ED.Assistant from EDCD coriolis-data.

    git clone --depth 1 https://github.com/EDCD/coriolis-data
    python3 tools/generate-engineering-catalog.py path/to/coriolis-data

Writes ED.Assistant/Domain/Engineering/EngineeringMaterials.Data.cs (materials, from the table
below) and ED.Assistant/Domain/Engineering/EngineeringCatalog.Data.cs (modules, blueprints and
experimental effects, from coriolis-data/modifications). Recipes name materials as the game
shows them; every name must map to a journal symbol here, or the script stops.

The blueprint data is Frontier Developments' game data, as published by EDCD (see
coriolis-data/LICENSE.md).
"""
import json
import os
import subprocess
import sys

# Material trader families, grade 1 first. (journal symbol, name in game)
RAW = [
    ("Raw material category 1", [("carbon", "Carbon"), ("vanadium", "Vanadium"), ("niobium", "Niobium"), ("yttrium", "Yttrium")]),
    ("Raw material category 2", [("phosphorus", "Phosphorus"), ("chromium", "Chromium"), ("molybdenum", "Molybdenum"), ("technetium", "Technetium")]),
    ("Raw material category 3", [("sulphur", "Sulphur"), ("manganese", "Manganese"), ("cadmium", "Cadmium"), ("ruthenium", "Ruthenium")]),
    ("Raw material category 4", [("iron", "Iron"), ("zinc", "Zinc"), ("tin", "Tin"), ("selenium", "Selenium")]),
    ("Raw material category 5", [("nickel", "Nickel"), ("germanium", "Germanium"), ("tungsten", "Tungsten"), ("tellurium", "Tellurium")]),
    ("Raw material category 6", [("rhenium", "Rhenium"), ("arsenic", "Arsenic"), ("mercury", "Mercury"), ("polonium", "Polonium")]),
    ("Raw material category 7", [("lead", "Lead"), ("zirconium", "Zirconium"), ("boron", "Boron"), ("antimony", "Antimony")]),
]
MANUFACTURED = [
    ("Chemical", [("chemicalstorageunits", "Chemical Storage Units"), ("chemicalprocessors", "Chemical Processors"),
                  ("chemicaldistillery", "Chemical Distillery"), ("chemicalmanipulators", "Chemical Manipulators"),
                  ("pharmaceuticalisolators", "Pharmaceutical Isolators")]),
    ("Thermic", [("temperedalloys", "Tempered Alloys"), ("heatresistantceramics", "Heat Resistant Ceramics"),
                 ("precipitatedalloys", "Precipitated Alloys"), ("thermicalloys", "Thermic Alloys"),
                 ("militarygradealloys", "Military Grade Alloys")]),
    ("Heat", [("heatconductionwiring", "Heat Conduction Wiring"), ("heatdispersionplate", "Heat Dispersion Plate"),
              ("heatexchangers", "Heat Exchangers"), ("heatvanes", "Heat Vanes"), ("protoheatradiators", "Proto Heat Radiators")]),
    ("Conductive", [("basicconductors", "Basic Conductors"), ("conductivecomponents", "Conductive Components"),
                    ("conductiveceramics", "Conductive Ceramics"), ("conductivepolymers", "Conductive Polymers"),
                    ("biotechconductors", "Biotech Conductors")]),
    ("Mechanical components", [("mechanicalscrap", "Mechanical Scrap"), ("mechanicalequipment", "Mechanical Equipment"),
                               ("mechanicalcomponents", "Mechanical Components"), ("configurablecomponents", "Configurable Components"),
                               ("improvisedcomponents", "Improvised Components")]),
    ("Capacitors", [("gridresistors", "Grid Resistors"), ("hybridcapacitors", "Hybrid Capacitors"),
                    ("electrochemicalarrays", "Electrochemical Arrays"), ("polymercapacitors", "Polymer Capacitors"),
                    ("militarysupercapacitors", "Military Supercapacitors")]),
    ("Shielding", [("wornshieldemitters", "Worn Shield Emitters"), ("shieldemitters", "Shield Emitters"),
                   ("shieldingsensors", "Shielding Sensors"), ("compoundshielding", "Compound Shielding"),
                   ("imperialshielding", "Imperial Shielding")]),
    ("Composite", [("compactcomposites", "Compact Composites"), ("filamentcomposites", "Filament Composites"),
                   ("highdensitycomposites", "High Density Composites"), ("fedproprietarycomposites", "Proprietary Composites"),
                   ("fedcorecomposites", "Core Dynamics Composites")]),
    ("Crystals", [("crystalshards", "Crystal Shards"), ("uncutfocuscrystals", "Flawed Focus Crystals"),
                  ("focuscrystals", "Focus Crystals"), ("refinedfocuscrystals", "Refined Focus Crystals"),
                  ("exquisitefocuscrystals", "Exquisite Focus Crystals")]),
    ("Alloys", [("salvagedalloys", "Salvaged Alloys"), ("galvanisingalloys", "Galvanising Alloys"),
                ("phasealloys", "Phase Alloys"), ("protolightalloys", "Proto Light Alloys"),
                ("protoradiolicalloys", "Proto Radiolic Alloys")]),
]
ENCODED = [
    ("Emission data", [("scrambledemissiondata", "Exceptional Scrambled Emission Data"), ("archivedemissiondata", "Irregular Emission Data"),
                       ("emissiondata", "Unexpected Emission Data"), ("decodedemissiondata", "Decoded Emission Data"),
                       ("compactemissionsdata", "Abnormal Compact Emissions Data")]),
    ("Wake scans", [("disruptedwakeechoes", "Atypical Disrupted Wake Echoes"), ("fsdtelemetry", "Anomalous FSD Telemetry"),
                    ("wakesolutions", "Strange Wake Solutions"), ("hyperspacetrajectories", "Eccentric Hyperspace Trajectories"),
                    ("dataminedwake", "Datamined Wake Exceptions")]),
    ("Shield data", [("shieldcyclerecordings", "Distorted Shield Cycle Recordings"), ("shieldsoakanalysis", "Inconsistent Shield Soak Analysis"),
                     ("shielddensityreports", "Untypical Shield Scans"), ("shieldpatternanalysis", "Aberrant Shield Pattern Analysis"),
                     ("shieldfrequencydata", "Peculiar Shield Frequency Data")]),
    ("Encryption files", [("encryptedfiles", "Unusual Encrypted Files"), ("encryptioncodes", "Tagged Encryption Codes"),
                          ("symmetrickeys", "Open Symmetric Keys"), ("encryptionarchives", "Atypical Encryption Archives"),
                          ("adaptiveencryptors", "Adaptive Encryptors Capture")]),
    ("Data archives", [("bulkscandata", "Anomalous Bulk Scan Data"), ("scanarchives", "Unidentified Scan Archives"),
                       ("scandatabanks", "Classified Scan Databanks"), ("encodedscandata", "Divergent Scan Data"),
                       ("classifiedscandata", "Classified Scan Fragment")]),
    ("Encoded firmware", [("legacyfirmware", "Specialised Legacy Firmware"), ("consumerfirmware", "Modified Consumer Firmware"),
                          ("industrialfirmware", "Cracked Industrial Firmware"), ("securityfirmware", "Security Firmware Patch"),
                          ("embeddedfirmware", "Modified Embedded Firmware")]),
]
# Misspellings in the source data
ALIASES = {"Adaptive Encyptors Capture": "adaptiveencryptors"}

# Module codes of coriolis-data/modifications/modules.json, named as in game (outfitting order kept by name sort)
MODULES = {
    "am": "Auto field maintenance unit", "bh": "Armour", "bl": "Beam laser", "bsg": "Bi-weave shield generator",
    "c": "Cannon", "cc": "Collector limpet controller", "ch": "Chaff launcher",
    "cs": "Cargo scanner", "csl": "Caustic sink launcher", "ec": "Electronic countermeasure", "fc": "Fragment cannon",
    "fi": "FSD interdictor", "fs": "Fuel scoop", "fsd": "Frame shift drive", "fx": "Fuel transfer limpet controller",
    "hb": "Hatch breaker limpet controller", "hr": "Hull reinforcement package", "hs": "Heat sink launcher",
    "kw": "Kill warrant scanner", "ls": "Life support", "mc": "Multi-cannon", "advmc": "Advanced multi-cannon",
    "mr": "Missile rack", "amr": "Advanced missile rack", "nl": "Mine launcher", "pa": "Plasma accelerator",
    "pc": "Prospector limpet controller", "pd": "Power distributor", "pl": "Pulse laser", "po": "Point defence",
    "pp": "Power plant", "psg": "Prismatic shield generator", "rf": "Refinery", "rg": "Rail gun", "s": "Sensors",
    "sb": "Shield booster", "scb": "Shield cell bank", "sg": "Shield generator", "ss": "Detailed surface scanner",
    "t": "Thrusters", "tp": "Torpedo pylon", "ul": "Burst laser", "ws": "Frame shift wake scanner",
}


def cs(text):
    return json.dumps(text, ensure_ascii=False)


def main(source):
    root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
    out = os.path.join(root, "ED.Assistant", "Domain", "Engineering")
    mods = os.path.join(source, "modifications")
    blueprints = json.load(open(os.path.join(mods, "blueprints.json"), encoding="utf-8"))
    specials = json.load(open(os.path.join(mods, "specials.json"), encoding="utf-8"))
    modules = json.load(open(os.path.join(mods, "modules.json"), encoding="utf-8"))
    commit = subprocess.run(["git", "-C", source, "rev-parse", "--short", "HEAD"],
                            capture_output=True, text=True).stdout.strip() or "unknown"

    by_name = dict(ALIASES)
    for kind, families in (("Raw", RAW), ("Manufactured", MANUFACTURED), ("Encoded", ENCODED)):
        for _, items in families:
            for symbol, name in items:
                by_name[name] = symbol

    def ingredients(components):
        missing = [n for n in components if n not in by_name]
        if missing:
            sys.exit(f"Unknown material names: {missing}")
        return "[" + ", ".join(f"new({cs(by_name[n])}, {c})" for n, c in components.items()) + "]"

    header = (f"// <auto-generated>\n// tools/generate-engineering-catalog.py from EDCD coriolis-data {commit}.\n"
              "// Do not edit: change the script or the source data and run it again.\n// </auto-generated>\n\n"
              "namespace ED.Assistant.Domain.Engineering;\n\n")

    # Materials
    lines = [header, "public static partial class EngineeringMaterials\n{\n",
             "\tprivate static EngineeringMaterial[] Build() =>\n\t[\n"]
    for kind, families in (("Raw", RAW), ("Manufactured", MANUFACTURED), ("Encoded", ENCODED)):
        for family, items in families:
            for grade, (symbol, name) in enumerate(items, start=1):
                lines.append(f"\t\tnew({cs(symbol)}, {cs(name)}, MaterialType.{kind}, {cs(family)}, {grade}),\n")
    lines.append("\t];\n}\n")
    open(os.path.join(out, "EngineeringMaterials.Data.cs"), "w", encoding="utf-8", newline="\n").write("".join(lines))

    # Pre-engineered effects (cargo rack "increased capacity") have no recipe: nothing to craft
    def craftable(key):
        grades = blueprints[key]["grades"]
        return any(g.get("components") for g in grades.values())

    # Modules, blueprints, experimentals: only what some module uses
    used_blueprints, used_specials, module_lines = set(), set(), []
    for code, name in sorted(MODULES.items(), key=lambda kv: kv[1]):
        entry = modules.get(code)
        keys = [k for k in (entry or {}).get("blueprints") or [] if craftable(k)]
        if not keys:
            print(f"Skipped {name} ({code}): nothing to craft")
            continue
        # Legacy effects ("Super penetrator (Legacy)") can't be applied any more: no recipe
        exps = [k for k in entry.get("specials") or [] if specials[k].get("components")]
        used_blueprints.update(keys)
        used_specials.update(exps)
        module_lines.append(f"\t\tnew({cs(name)}, [{', '.join(cs(k) for k in keys)}], [{', '.join(cs(k) for k in exps)}]),\n")
    unnamed = [c for c, e in modules.items()
               if c not in MODULES and any(craftable(k) for k in e.get("blueprints") or [])]
    if unnamed:
        sys.exit(f"Engineerable modules without a name: {unnamed}")

    lines = [header, "public static partial class EngineeringCatalog\n{\n",
             "\tprivate static EngineeringModule[] BuildModules() =>\n\t[\n", *module_lines, "\t];\n\n",
             "\tprivate static Blueprint[] BuildBlueprints() =>\n\t[\n"]
    for key in sorted(used_blueprints):
        bp = blueprints[key]
        grades = sorted(bp["grades"].items(), key=lambda kv: int(kv[0]))
        if [int(g) for g, _ in grades] != list(range(1, len(grades) + 1)):
            sys.exit(f"Blueprint {key} skips a grade")
        recipe = ",\n\t\t\t".join(ingredients(g["components"]) for _, g in grades)
        lines.append(f"\t\tnew({cs(key)}, {cs(bp['name'])},\n\t\t[\n\t\t\t{recipe}\n\t\t]),\n")
    lines.append("\t];\n\n\tprivate static Experimental[] BuildExperimentals() =>\n\t[\n")
    for key in sorted(used_specials):
        sp = specials[key]
        lines.append(f"\t\tnew({cs(key)}, {cs(sp['name'])}, {cs(sp.get('description', ''))}, "
                     f"{ingredients(sp['components'])}),\n")
    lines.append("\t];\n}\n")
    open(os.path.join(out, "EngineeringCatalog.Data.cs"), "w", encoding="utf-8", newline="\n").write("".join(lines))
    print(f"{len(module_lines)} modules, {len(used_blueprints)} blueprints, {len(used_specials)} experimentals")


if __name__ == "__main__":
    if len(sys.argv) != 2:
        sys.exit(__doc__)
    main(sys.argv[1])
