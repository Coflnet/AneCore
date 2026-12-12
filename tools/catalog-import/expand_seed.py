#!/usr/bin/env python3
"""Import exact, source-backed model names beyond the original category caps."""
import argparse
import hashlib
import json
import re
from collections import defaultdict
from pathlib import Path

import build_seed as seed
import normalize as nz

REVISION = "c52a04ca9465c83997ed335f7767b09a2005dd26"
SOURCE = "seed:docyx-pc-part-dataset-2026-10"
COOLER_SOURCE = "seed:docyx-pc-part-dataset-2026-11"
# Pin the input bytes as well as the revision; never silently ingest changed upstream data.
INPUTS = {
    "monitor": ("57a6cdb4c1798e47160cb44596c7303e9817daecaa9ffe6a0f31072da75d8042", "monitors", seed.CAT_MONITOR,
                ("screen_size", "resolution", "refresh_rate")),
    "motherboard": ("7bf4ecb66756c40234ccc1f6e2e43ca477dea7ef3f6e5c92d9b432d5776c6a1b", "motherboards", seed.CAT_MOBO,
                    ("socket", "form_factor")),
    "cpu": ("1e3fd9ba6bf11fca4217675d67ed5edd0d60cc6cb2604418c443cf474fe58c1c", "cpu", seed.CAT_CPU,
            ("core_count", "core_clock", "boost_clock", "microarchitecture", "tdp", "graphics")),
    "internal-hard-drive": ("0634f9c8157d649cf4e6a67ffcaa69ae22695f7a0befb1c60fdfffe921845d3b", "storage", seed.CAT_STORAGE,
                            ("type", "form_factor", "interface")),
    "memory": ("2c70f628bebd31bb47ef5b46b39de52c41a417b17dfcc0c63991b2d27310de63", "ram", seed.CAT_RAM,
               ("speed", "modules", "cas_latency")),
    "headphones": ("84b601bafaeb48f981eda8caa00cc58e7812465c6b89044064ab0e78327c753c", "headphones", seed.CAT_HEADPHONES,
                   ("wireless", "microphone", "type", "enclosure_type")),
    "cpu-cooler": ("c06fa7387cf1accff1ed6889cfe6e9bcec358d3a6eac014448877dd2aa680798", "cpu-coolers",
                   ["Elektronik", "Elektronisches Zubehör", "Computerkomponenten", "Computer-Kühlkomponenten"],
                   ("rpm", "noise_level", "color", "size")),
}
COMPOUND_BRANDS = ("Cooler Master", "Turtle Beach", "Cyber Acoustics", "Harman Kardon", "Altec Lansing",
                   "Mad Catz", "Final Audio", "Titan Army", "Western Digital", "Silicon Power", "SK Hynix",
                   "Oyen Digital", "Super Talent", "Neo Forza", "Fantom Drives", "Edge Tech")
COOLER_BRANDS = ("Amazon Basics", "be quiet!", "Fractal Design", "Geometric Future", "Iceberg Thermal",
                 "In Win", "Lian Li", "Mars Gaming", "PC Cooler", "Zero Infinity")
# Reviewed spelling variants in the pinned source; never compact arbitrary model/SKU names.
CANONICAL_NAMES = {
    "Kingston SSD Now mS200": "Kingston SSDNow mS200",
    "AKG K271 MK II": "AKG K271MKII",
    "Audio-Technica ATHM50S": "Audio-Technica ATH-M50S",
    "Coby CVH32": "Coby CV-H32",
}


# Manufacturer-reviewed redundant imported names (GW2255, D2343PB-BN, HP5043, HP59MICWH).
# Keep the existing canonical row's specifications; do not synthesize conflicting provider fields.
RETIRED_NAMES = {
    "BenQ BENQGW2255": "BenQ GW2255",
    "LG LG-D2343PB-BN": "LG D2343PB-BN",
    "RCA RCAHP5043": "RCA HP5043",
    "RCA RCAHP59MICWH": "RCA HP59MICWH",
}


def add_monitor_specs(product, rows):
    attributes = product["possibleAttributes"]
    if not rows or any(f'{row.get("screen_size")}"' not in attributes.get("screen_size", []) for row in rows):
        return False
    added = []
    for field, format_value in (
        ("resolution", lambda value: "x".join(map(str, value))),
        ("refresh_rate", lambda value: f"{value}Hz"),
        ("panel_type", str),
    ):
        value = rows[0].get(field)
        if field in attributes or not value or any(row.get(field) != value for row in rows):
            continue
        # AOC publishes 1920x1080 for this exact model, conflicting with the pinned source.
        if field == "resolution" and product["id"] == "aoc-27g4xe" and value == [1980, 1080]:
            continue
        attributes[field] = [format_value(value)]
        added.append(field)
    if added:
        implied = attributes.setdefault("implied_attributes", [])
        implied.extend(field for field in added if field not in implied)
    return bool(added)


def expand(raw_dir, only=None):
    inputs = {source: config for source, config in INPUTS.items() if only is None or source == only}
    paths = sorted(Path(seed.SEED_DIR).glob("*.json"))
    # Keep curated aliases/attributes and stable ids intact. Ignore previous copies of outputs being regenerated.
    base = {f.stem: json.loads(f.read_text())["products"] for f in paths
            if not f.stem.endswith("-expanded")}
    existing = [p for products in base.values() for p in products]
    ids = {p["id"] for p in existing}
    aliases = {tuple(nz.matcher_tokens(a)) for p in existing for a in p["aliases"]}
    for source_file, (digest, category, path, fields) in inputs.items():
        brands = COMPOUND_BRANDS
        if source_file == "cpu-cooler":
            # Also protect identities from other expansion runs, including GPU and camera imports.
            outputs = {f"{category}-expanded" for _, category, _, _ in inputs.values()}
            prior = [p for f in paths if f.stem.endswith("-expanded") and f.stem not in outputs
                     for p in json.loads(f.read_text())["products"]]
            existing.extend(prior)
            ids.update(p["id"] for p in prior)
            aliases.update(tuple(nz.matcher_tokens(a)) for p in prior for a in p["aliases"])
            brands += COOLER_BRANDS
        data = (raw_dir / f"pcpp-{source_file}.json").read_bytes()
        if hashlib.sha256(data).hexdigest() != digest:
            raise ValueError(f"{source_file}: input differs from pinned dataset {REVISION}")
        groups = defaultdict(list)
        for row in json.loads(data):
            name = (row.get("name") or "").strip()
            if name in RETIRED_NAMES:
                continue  # Exact pinned-source duplicates only; unresolved RCA models stay distinct.
            # Names without a model number are often umbrella families (LG UltraGear, HP OMEN),
            # which mix unrelated devices. Never manufacture variants from specs to fill those gaps.
            if (len(name.split()) < 2 or name.split()[0].casefold() == name.split()[1].casefold()
                    or not any(c.isdigit() for c in name.split(" ", 1)[1])):
                continue
            if source_file == "memory" and not any(c.isdigit() for c in re.sub(r"\s+\d+\s+GB$", "", name)):
                continue  # A capacity alone does not distinguish a RAM kit's generation/speed.
            groups[tuple(nz.matcher_tokens(CANONICAL_NAMES.get(name, name)))].append(row)
        if source_file == "monitor":
            monitors = base.get(category, [])
            enriched = [
                add_monitor_specs(product, groups.get(tuple(nz.matcher_tokens(product["model"])), []))
                for product in monitors
            ]
            if any(enriched):
                seed.write_seed(category, monitors)
        products = []
        ambiguous = 0
        for key, rows in sorted(groups.items()):
            # Same marketing name may describe different sizes/panels, sockets or wireless variants.
            # A broad alias would merge those devices; omit the whole ambiguous name instead.
            if any(len({json.dumps(r.get(field), sort_keys=True) for r in rows}) != 1 for field in fields):
                ambiguous += 1
                continue
            if source_file == "headphones" and rows[0].get("microphone") is not False:
                continue  # Headsets need their own category/guard treatment.
            name = sorted(CANONICAL_NAMES.get(r["name"].strip(), r["name"].strip()) for r in rows)[0]
            pid = nz.slugify(name)
            if pid in ids or key in aliases:
                continue
            brand = next((b for b in brands if name.startswith(b + " ")), name.split()[0])
            possible = {}
            if source_file == "monitor" and rows[0].get("screen_size"):
                possible["screen_size"] = [f'{rows[0]["screen_size"]}"']
            if source_file == "internal-hard-drive":
                possible["storage_size"] = sorted({nz.fmt_storage(r["capacity"]) for r in rows if r.get("capacity")})
            if source_file == "memory" and rows[0].get("modules"):
                count, capacity = rows[0]["modules"]
                possible["ram_size"] = [nz.fmt_ram(count * capacity)]
            reviewed_aliases = {name} | {r["name"].strip() for r in rows if r["name"].strip() in CANONICAL_NAMES}
            reviewed_aliases |= {alias for alias, canonical in RETIRED_NAMES.items() if canonical == name}
            product = seed.make_product(pid, brand, name, name, path, "electronics",
                                        reviewed_aliases, "docyx-pc-part-dataset", possible)
            product["source"] = COOLER_SOURCE if source_file == "cpu-cooler" else SOURCE
            if source_file == "monitor":
                add_monitor_specs(product, rows)
            products.append(product)
            ids.add(pid)
            aliases.add(key)
        # Only exact source names are aliases; no brandless codes, inferred sizes or SKU cross products.
        excludes = nz.compute_prefix_exclude_terms({p["id"]: set(p["aliases"]) for p in existing + products})
        for product in products:
            product["excludeTerms"] = sorted(excludes[product["id"]])
        seed.write_seed(category + "-expanded", sorted(products, key=lambda p: p["id"]))
        existing.extend(products)
        print(f"{category}: {len(products)} additions; {ambiguous} ambiguous source names omitted")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--raw-dir", type=Path, required=True)
    parser.add_argument("--only", choices=INPUTS, help="regenerate only the named source category")
    args = parser.parse_args()
    expand(args.raw_dir, args.only)
