#!/usr/bin/env python3
"""Generates the ship engineering data of ED.Assistant from EDCD coriolis-data and EDEngineer.

    git clone --depth 1 https://github.com/EDCD/coriolis-data
    git clone --depth 1 https://github.com/msarilar/EDEngineer
    python3 tools/generate-engineering-catalog.py path/to/coriolis-data path/to/EDEngineer

Writes ED.Assistant/Domain/Engineering/EngineeringMaterials.Data.cs (materials, from the table
below) and ED.Assistant/Domain/Engineering/EngineeringCatalog.Data.cs (modules, blueprints and
experimental effects, from coriolis-data/modifications). Recipes name materials as the game
shows them; every name must map to a journal symbol here, or the script stops.

With EDEngineer, also writes ED.Assistant/Domain/Engineering/EngineerCatalog.Data.cs: the
engineers (their bases, from the table below) and the highest grade each one engineers every
module's blueprints to (EDEngineer/Resources/Data/blueprints.json, matched to the coriolis
blueprints by name, else by grade uuid). Every engineer it names must be in the table.

The blueprint data is Frontier Developments' game data, as published by EDCD (see
coriolis-data/LICENSE.md) and by EDEngineer (MIT, see EDEngineer/LICENSE).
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

# The engineers: (name as the journal writes it, system, base, "Ship" or "OnFoot"). Bases are
# entered by hand (neither source has them); Colonia's engineers included.
ENGINEERS = [
    ("Bill Turner", "Alioth", "Turner Metallics Inc", "Ship"),
    ("Broo Tarquin", "Muang", "Broo's Legacy", "Ship"),
    ("Chloe Sedesi", "Shenve", "Cinder Dock", "Ship"),
    ("Colonel Bris Dekker", "Sol", "Dekker's Yard", "Ship"),
    ("Didi Vatermann", "Leesti", "Vatermann LLC", "Ship"),
    ("Elvira Martuuk", "Khun", "Long Sight Base", "Ship"),
    ("Etienne Dorn", "Los", "Kraken's Retreat", "Ship"),
    ("Felicity Farseer", "Deciat", "Farseer Inc", "Ship"),
    ("Hera Tani", "Kuwemaki", "The Jet's Hole", "Ship"),
    ("Juri Ishmaak", "Giryak", "Pater's Memorial", "Ship"),
    ("Lei Cheung", "Laksak", "Trader's Rest", "Ship"),
    ("Liz Ryder", "Eurybia", "Demolition Unlimited", "Ship"),
    ("Lori Jameson", "Shinrarta Dezhra", "Jameson Base", "Ship"),
    ("Marco Qwent", "Sirius", "Qwent Research Base", "Ship"),
    ("Marsha Hicks", "Tir", "The Watchtower", "Ship"),
    ("Mel Brandon", "Luchtaine", "The Brig", "Ship"),
    ("Petra Olmanova", "Asura", "Sanctuary", "Ship"),
    ("Professor Palin", "Arque", "Abel Laboratory", "Ship"),
    ("Ram Tah", "Meene", "Phoenix Base", "Ship"),
    ("Selene Jean", "Kuk", "Prospector's Rest", "Ship"),
    ("The Dweller", "Wyrd", "Black Hide", "Ship"),
    ("The Sarge", "Beta-3 Tucani", "The Beach", "Ship"),
    ("Tiana Fortune", "Achenar", "Fortune's Loss", "Ship"),
    ("Tod 'The Blaster' McQuinn", "Wolf 397", "Trophy Camp", "Ship"),
    ("Zacariah Nemo", "Yoru", "Nemo Cyber Party Base", "Ship"),
    ("Baltanos", "Deriso", "The Divine Apparatus", "OnFoot"),
    ("Domino Green", "Orishis", "The Jackrabbit", "OnFoot"),
    ("Eleanor Bresa", "Desy", "Bresa Modifications", "OnFoot"),
    ("Hero Ferrari", "Siris", "Nevermore Terrace", "OnFoot"),
    ("Jude Navarro", "Aurai", "Marshall's Drift", "OnFoot"),
    ("Kit Fowler", "Capoya", "The Last Call", "OnFoot"),
    ("Oden Geiger", "Candiaei", "Ankh's Promise", "OnFoot"),
    ("Rosa Dayette", "Kojeara", "Rosa's Shop", "OnFoot"),
    ("Terra Velasquez", "Shou Xing", "Rascal's Choice", "OnFoot"),
    ("Uma Laszlo", "Xuane", "Laszlo's Resolve", "OnFoot"),
    ("Wellington Beck", "Jolapa", "Beck Facility", "OnFoot"),
    ("Yarden Bond", "Bayan", "Salamander Bank", "OnFoot"),
    ("Yi Shen", "Einheriar", "Eidolon Hall", "OnFoot"),
]

# EDEngineer module types, as the modules above (one type can be several modules)
EDENGINEER_TYPES = {
    "Armour": ["Armour"], "Auto Field-Maintenance Unit": ["Auto field maintenance unit"], "Beam Laser": ["Beam laser"],
    "Burst Laser": ["Burst laser"], "Cannon": ["Cannon"], "Chaff Launcher": ["Chaff launcher"],
    "Collector Limpet Controller": ["Collector limpet controller"], "Electronic Countermeasure": ["Electronic countermeasure"],
    "Fragment Cannon": ["Fragment cannon"], "Frame Shift Drive": ["Frame shift drive"],
    "Frame Shift Drive Interdictor": ["FSD interdictor"], "Fuel Scoop": ["Fuel scoop"],
    "Fuel Transfer Limpet Controller": ["Fuel transfer limpet controller"],
    "Hatch Breaker Limpet Controller": ["Hatch breaker limpet controller"],
    "Heat Sink Launcher": ["Heat sink launcher", "Caustic sink launcher"],
    "Hull Reinforcement Package": ["Hull reinforcement package"], "Kill Warrant Scanner": ["Kill warrant scanner"],
    "Life Support": ["Life support"], "Manifest Scanner": ["Cargo scanner"], "Mine Launcher": ["Mine launcher"],
    "Missile Rack": ["Missile rack", "Advanced missile rack"], "Multi-cannon": ["Multi-cannon", "Advanced multi-cannon"],
    "Plasma Accelerator": ["Plasma accelerator"], "Point Defence": ["Point defence"], "Power Distributor": ["Power distributor"],
    "Power Plant": ["Power plant"], "Prospector Limpet Controller": ["Prospector limpet controller"],
    "Pulse Laser": ["Pulse laser"], "Rail Gun": ["Rail gun"], "Refinery": ["Refinery"], "Sensors": ["Sensors"],
    "Shield Booster": ["Shield booster"], "Shield Cell Bank": ["Shield cell bank"],
    "Shield Generator": ["Shield generator", "Bi-weave shield generator", "Prismatic shield generator"],
    "Surface Scanner": ["Detailed surface scanner"], "Thrusters": ["Thrusters"], "Torpedo Pylon": ["Torpedo pylon"],
    "Wake Scanner": ["Frame shift wake scanner"],
}

# EDEngineer blueprint names that differ from coriolis-data's (compared lower case)
EDENGINEER_NAMES = {
    "fast scanner": "fast scan", "long range scanner": "long range", "wide angle scanner": "wide angle",
    "overcharged weapon": "overcharged", "sturdy mount": "sturdy",
}


def engineer_key(name):
    """'Tod 'The Blaster' McQuinn' and 'Tod McQuinn' are one engineer: nicknames in quotes left out."""
    parts, quoted = [], False
    for word in name.split():
        if word.startswith("'") or word.startswith('"'):
            quoted = True
        if not quoted:
            parts.append(word.lower())
        if quoted and (word.endswith("'") or word.endswith('"')):
            quoted = False
    return " ".join(parts)


def cs(text):
    return json.dumps(text, ensure_ascii=False)


def main(source, edengineer=None):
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

    if edengineer:
        module_keys = {}
        for code, name in MODULES.items():
            entry = modules.get(code) or {}
            module_keys[name] = [k for k in entry.get("blueprints") or [] if craftable(k)]
        write_engineers(edengineer, header, out, blueprints, module_keys)


def write_engineers(edengineer, header, out, blueprints, module_keys):
    data = json.load(open(os.path.join(edengineer, "EDEngineer", "Resources", "Data", "blueprints.json"), encoding="utf-8-sig"))
    commit = subprocess.run(["git", "-C", edengineer, "rev-parse", "--short", "HEAD"],
                            capture_output=True, text=True).stdout.strip() or "unknown"
    # "... from EDCD coriolis-data 0db9234." -> "... from EDCD coriolis-data 0db9234 and EDEngineer 2cadd66 (MIT)."
    header = header.replace(".\n// Do not edit", f" and EDEngineer {commit} (MIT).\n// Do not edit", 1)
    by_uuid = {g["uuid"]: (key, int(grade)) for key, bp in blueprints.items() for grade, g in bp["grades"].items() if "uuid" in g}
    engineers = {engineer_key(name): name for name, _, _, _ in ENGINEERS}

    # (module, blueprint) -> {engineer: highest grade}
    skills = {}
    unknown = set()
    for item in data:
        if "Grade" not in item or item["Type"] not in EDENGINEER_TYPES or "refill" in item["Name"].lower():
            continue
        for module in EDENGINEER_TYPES[item["Type"]]:
            keys = module_keys.get(module) or []
            # By name first: a few of EDEngineer's uuids point at another blueprint of the module
            wanted = EDENGINEER_NAMES.get(item["Name"].lower(), item["Name"].lower())
            named = [k for k in keys if blueprints[k]["name"].lower() == wanted]
            key = named[0] if len(named) == 1 else None
            if key is None and item.get("CoriolisGuid") in by_uuid and by_uuid[item["CoriolisGuid"]][0] in keys:
                key = by_uuid[item["CoriolisGuid"]][0]
            if key is None:
                sys.exit(f"No blueprint of {module} matches EDEngineer's {item['Type']} / {item['Name']}")
            for engineer in item.get("Engineers") or []:
                if engineer.startswith("@"):  # synthesis, technology broker...
                    continue
                name = engineers.get(engineer_key(engineer))
                if name is None:
                    unknown.add(engineer)
                    continue
                grades = skills.setdefault((module, key), {})
                grades[name] = max(grades.get(name, 0), int(item["Grade"]))
    if unknown:
        sys.exit(f"Engineers missing from ENGINEERS: {sorted(unknown)}")

    lines = [header, "public static partial class EngineerCatalog\n{\n",
             "\tprivate static Engineer[] BuildEngineers() =>\n\t[\n"]
    for name, system, base, kind in ENGINEERS:
        lines.append(f"\t\tnew({cs(name)}, {cs(system)}, {cs(base)}, EngineerKind.{kind}),\n")
    lines.append("\t];\n\n\tprivate static EngineerSkill[] BuildSkills() =>\n\t[\n")
    for (module, key), grades in sorted(skills.items()):
        best = sorted(grades.items(), key=lambda kv: (-kv[1], kv[0]))
        engineers_cs = ", ".join(f"new({cs(name)}, {grade})" for name, grade in best)
        lines.append(f"\t\tnew({cs(module)}, {cs(key)}, [{engineers_cs}]),\n")
    lines.append("\t];\n}\n")
    open(os.path.join(out, "EngineerCatalog.Data.cs"), "w", encoding="utf-8", newline="\n").write("".join(lines))
    print(f"{len(ENGINEERS)} engineers, {len(skills)} module blueprints with engineers")


if __name__ == "__main__":
    if len(sys.argv) not in (2, 3):
        sys.exit(__doc__)
    main(sys.argv[1], sys.argv[2] if len(sys.argv) == 3 else None)
