# catalog-import

Reproducible importer that builds `AneCore/KnownProducts/Seed/<category>.json` from open datasets. See
`../../KnownProducts/Seed/ATTRIBUTION.md` for exact source URLs, licences and retrieval date.

This directory is Python 3, stdlib + nothing else (no `requests` dependency was actually needed - `curl`/
`git` cover every fetch). It is **excluded from the AneCore library build** (see the `Compile Remove`/
`Content Remove`/etc. entries in `../../AneCore.csproj`) and is never vendored/shipped.

## Layout

- `lib/normalize.py` - slug/alias helpers, and the sibling-exclude-term generator
  (`compute_prefix_exclude_terms`) shared by every category builder.
- `lib/techapi.py` - parses a local sparse checkout of GetTechAPI/TechAPI; the smartphone name cleaner
  (`clean_phone_name`) that turns "Samsung SM-G991B Galaxy S21 5G UW Dual SIM TD-LTE US 128GB" into the
  base model "Galaxy S21".
- `lib/docyx.py` - parses docyx/pc-part-dataset json exports (GPU chipset/CPU model dedup).
- `lib/ios_devices.py` - parses pbakondy/ios-device-list json exports (colour/size matrices).
- `build_seed.py` - orchestrates everything, writes the seed files.
- `eval/` - real listing titles pulled from the public Ane API + the matcher's output on them, used for
  the precision evaluation (see the task's final report for numbers). Kept (not cleaned up) per the task
  brief; contains only public listing titles, no seller names or URLs.

## Re-running the import

Audit every embedded product with the matcher's actual normalization (JSON output; nonzero exit for
duplicate IDs or aliases claimed by different products):

```bash
dotnet run --project tools/eval-runner -- --audit
# Or audit an exported JSON array of live KnownProduct rows:
dotnet run --project tools/eval-runner -- --audit /path/to/catalog.json
```

Name/model and compact model collisions are review candidates, never automatic merge instructions.
The October 2026 review found four spelling duplicates in the pinned PCPartPicker source:
`SSD Now mS200`/`SSDNow mS200`, `K271 MK II`/`K271MKII`, `ATH-M50S`/`ATHM50S`, and
`CV-H32`/`CVH32`. `expand_seed.py` records only these reviewed equivalences, preserving both aliases
and source capacity options. Limited editions such as `ATHM50S/LE` retain their own identity.
The model anchors were checked against [Kingston's mS200 datasheet](https://www.kingston.com/datasheets/SMS200S3_us.pdf),
[AKG's K271 MKII specifications](https://www.akg.com/K271MKII.html),
[Audio-Technica's ATH-M50s specifications](https://www.audio-technica.com/en-us/ath-m50s), and
[Coby's CV-H32 specification sheet](https://www.manualslib.com/manual/393793/Coby-Cvh32-Headphones-Semi-Open.html).

```bash
# 1. Fetch every source into a scratch dir (anywhere outside the repo - never vendor these).
RAW=/path/to/scratch/catalog-research
mkdir -p "$RAW"

# docyx/pc-part-dataset (MIT) - small enough to fetch directly, no clone
for f in video-card cpu monitor motherboard headphones internal-hard-drive memory; do
  curl -s "https://raw.githubusercontent.com/docyx/pc-part-dataset/main/data/json/$f.json" -o "$RAW/pcpp-$f.json"
done

# pbakondy/ios-device-list (MIT)
for f in iphone ipad ipad_air ipad_mini ipad_pro apple_watch airpods devices; do
  curl -s "https://raw.githubusercontent.com/pbakondy/ios-device-list/master/$f.json" -o "$RAW/ios-$f.json"
done

# leavestylecode/CameraDatabase (MIT)
curl -s "https://raw.githubusercontent.com/leavestylecode/CameraDatabase/main/data/camera_data.csv" -o "$RAW/camera_data.csv"

# Google Play supported devices CSV (UTF-16 -> UTF-8; alias source, not currently consumed - see ATTRIBUTION.md)
curl -s "https://storage.googleapis.com/play_public/supported_devices.csv" -o "$RAW/play_devices_raw.csv"
iconv -f UTF-16LE -t UTF-8 "$RAW/play_devices_raw.csv" -o "$RAW/play_devices_utf8.csv"

# 2. GetTechAPI/TechAPI (CC-BY-SA 4.0) - 1.6GB full repo, so a partial/sparse clone of only the
#    brand+category directories actually used (samsung/google/xiaomi phones, a handful of laptop/tablet/
#    watch brands, monitors). ~104MB, ~26k files.
TECHAPI=/path/to/scratch/techapi-scratch/repo
mkdir -p "$(dirname "$TECHAPI")" && cd "$(dirname "$TECHAPI")"
git clone --filter=blob:none --sparse --depth 1 --branch develop https://github.com/GetTechAPI/TechAPI.git repo
cd repo
git sparse-checkout init --no-cone
cat > .git/info/sparse-checkout <<'EOF'
data/smartphone/samsung
data/smartphone/google
data/smartphone/xiaomi
data/laptop/lenovo
data/laptop/dell
data/laptop/hp
data/laptop/asus
data/tablet/apple
data/tablet/samsung
data/tablet/lenovo
data/watch/apple
data/watch/samsung
data/monitor
EOF
git checkout develop

# 3. Build the seed files (writes AneCore/KnownProducts/Seed/*.json + this dir's own outputs)
cd /path/to/AneCore/tools/catalog-import
python3 build_seed.py --raw-dir "$RAW" --techapi-repo "$TECHAPI"

# 4. Clean up the scratch dirs - never commit them
rm -rf "$RAW" "$(dirname "$TECHAPI")"
```

## Category paths (UnifiedCategories.json)

Every `categories` array in the generated seed files is a verbatim label path copied from
`AneCore/Categories/UnifiedCategories.json` (never invented) - found with:

```python
import json
d = json.load(open("AneCore/Categories/UnifiedCategories.json"))
def walk(node, path):
    yield path + [node["label"]], node.get("slug")
    for c in node.get("subCategories") or []:
        yield from walk(c, path + [node["label"]])
# then grep the (path, slug) pairs for the category you're looking for
```

The paths used (see `build_seed.py`'s `CAT_*` constants):

| Category | Path | Notes |
| --- | --- | --- |
| Smartphones | Elektronik > Kommunikationsgeräte > Telefone > Mobiltelefone | same as the existing iPhone seed |
| Tablets | Elektronik > Computer > Tablet-PCs | |
| Laptops | Elektronik > Computer > Laptops | |
| GPUs | Elektronik > Elektronisches Zubehör > Computerkomponenten > Computer-Steckkarten > Grafikkarten & Videoadapter | |
| CPUs | Elektronik > Elektronisches Zubehör > Computerkomponenten > Prozessoren | |
| RAM | Elektronik > Elektronisches Zubehör > Speicher > RAM | |
| Motherboards | Elektronik > Elektronische Leiterplatten & Bauteile > Leiterplatten > Computer-Leiterplatten > Motherboards | |
| SSD/storage | Elektronik > Elektronisches Zubehör > Computerkomponenten > Speichergeräte > Festplatten | no separate "SSD" node exists; this is also where HDDs live |
| Monitors | Elektronik > Video > Computermonitore | |
| Headphones | Elektronik > Audio > Audiokomponenten > Kopfhörer & Headsets > Kopfhörer | also used for AirPods |
| Cameras | Kameras & Optik > Kameras > Digitalkameras | |
| Game consoles | Elektronik > Videospielkonsolen | |
| Smartwatches | Bekleidung & Accessoires > Schmuck > Armbanduhren & Taschenuhren | **caveat**: no dedicated smartwatch node exists anywhere in UnifiedCategories.json (checked exhaustively - grep the whole tree for "Uhr"/"Wearable"/"Tragbare", nothing electronics-specific comes up); this "wristwatches & pocket watches" path is the closest real one and is documented here as a known gap, not an invented label |

## TechAPI `verified: true` coverage by category (spot-checked 2026-09-28)

| Category (brand sample) | Total files | `verified: true` |
| --- | --- | --- |
| smartphone/samsung | 13,784 | 3,247 |
| smartphone/google | 697 | ~200 |
| smartphone/xiaomi | 7,588 | ~1,900 |
| laptop/lenovo | 459 | 6 |
| tablet/apple | 218 | 1 |
| tablet/samsung | 589 | 40 |
| watch/apple | 130 | 33 |
| monitor (all brands) | 882 | 0 |

Smartphones (phonedb.net/GSMArena-sourced) are verified thoroughly; laptop/tablet/monitor records are
overwhelmingly sourced from unverified community datasets. The task's "only use `verified: true` records"
rule therefore made TechAPI usable mechanically for phones only. See "Apple laptop/tablet/watch" and
"Consoles" below for how the other categories were populated instead.

## Apple laptop/tablet/watch/audio (hand-curated, not pipeline-derived)

`apple-ipad.json`, `apple-macbook.json`, `apple-watch.json`'s post-2023 entries, and the one
hand-added AirPods 4 entry in `apple-airpods.json` are **not** generated from a bulk scrape. Given
TechAPI's near-zero verified coverage for these categories (table above), and Apple's own lineup being
small (a few dozen models total across a decade), stable and extremely well documented, these are
hand-authored against Apple's published tech specs and cross-checked against pbakondy/ios-device-list
(MIT, verified colour/size matrices, coverage ends ~2023) where it applies. This mirrors the exact
latitude the task explicitly grants for game consoles ("keep attribute options only where the source or
your certain knowledge supports them"), extended to the other small/well-known Apple lineups for the same
reason. `lenovo-thinkpad.json` similarly falls back to a hand-curated list of recent ThinkPad generations
(T/X/L/P series 2019-2024) for the same "too little verified data" reason - storage/RAM are left free
(empty `possibleAttributes`) since ThinkPads are business laptops sold configure-to-order.

## Consoles (Wikidata query + hand-curation)

The query run against https://query.wikidata.org/sparql (class "video game console model", Q56682555):

```sparql
SELECT ?item ?itemLabel ?manufacturerLabel ?releaseDate WHERE {
  ?item wdt:P31 wd:Q56682555 .
  OPTIONAL { ?item wdt:P176 ?manufacturer . }
  OPTIONAL { ?item wdt:P577 ?releaseDate . }
  SERVICE wikibase:label { bd:serviceParam wikibase:language "en". }
}
ORDER BY ?releaseDate
```

returned 128 results, but almost none of the mainstream consoles (PlayStation 5, Xbox Series X/S,
Nintendo Switch) are consistently typed as direct instances of Q56682555 in Wikidata - most results were
obscure/unnamed prototype items, and a manual grep for "PlayStation"/"Xbox"/"Switch"/"Steam Deck" in the
results found only 3 matches (Xbox 360 S, "Xbox Series X and Series S" as one combined item, and one
special-edition Switch OLED). This is too sparse and inconsistently modelled to drive `game-consoles.json`
mechanically. Per the task's explicit allowance ("hand-check the resulting list is sane... keep attribute
options only where the source or your certain knowledge supports them"), the 22 entries in
`game-consoles.json` were hand-curated against public manufacturer specifications instead, with storage
options only set for well-established retail SKUs (e.g. PS5 825GB/1TB, Xbox Series S 512GB/1TB) and colour
always left free.

## Coverage gaps (task-scoped "out of scope" categories)

No adequate open dataset was found for: **TVs, printers, networking equipment, household appliances,
power tools, e-bikes, e-readers**. Per the task brief, no data was invented for these; they are simply not
covered by this pass.

Within the categories that *were* covered, known gaps/simplifications (all driven by the time-boxed scope
of this pass, documented rather than silently cut):

- **Monitors**: docyx/pc-part-dataset lists ~5,000 individual monitor SKUs; even restricted to
  well-known gaming/pro series name patterns (Dell UltraSharp/Alienware, LG UltraGear/UltraFine, Samsung
  Odyssey, Asus ROG/TUF/ProArt, BenQ MOBIUZ/Zowie, AOC Agon, Acer Predator/Nitro, MSI MAG/MPG/Optix,
  ViewSonic Elite/VX/VP) that still leaves ~720 matches. `monitors.json` is capped to the first 150
  alphabetically - **not** a popularity-ranked cut (docyx carries no sales-volume signal), a known
  limitation to revisit if monitor listings turn out to need broader coverage.
- **RAM/motherboards/storage**: capped to 30 entries each (well-known kit/board/drive family names -
  Corsair Vengeance/Dominator, G.Skill Trident Z/Ripjaws, Kingston Fury; Asus/MSI/Gigabyte/ASRock
  B550/X570/B650/X670/Z690/Z790/B760 boards; Samsung 970/980/990 EVO/PRO, WD Black/Blue SN-series,
  Crucial MX500/P-series SSDs) rather than the full docyx catalogues, which are themselves already a
  curated PCPartPicker subset, not exhaustive.
- **Headphones**: 40 entries across Bose QuietComfort/SoundLink, Sony WH-/WF-series, Sennheiser
  Momentum/HD, JBL Tune/Live/Quantum, Beats Studio/Solo/Fit - the brands/lines most likely to appear in
  German second-hand listings; not exhaustive.
- **Cameras**: Canon EOS, Sony Alpha and Nikon Z bodies from 2015 onward, CameraDatabase-sourced (69
  total before the 2015 cutoff trimmed a handful of very old EOS models) plus 4 hand-curated newer Sony
  bodies (`build_cameras_additional_sony` - A7 IV, A7R V, A9 III, A1) added in the second pass since
  CameraDatabase's own Sony coverage stops around 2019; still not exhaustive (e.g. no Nikon/Canon bodies
  past CameraDatabase's own cutoff have been hand-added).
- **Xiaomi**: covers the Mi/Xiaomi numbered flagship line, Redmi Note (from 2019, widened from 2020 in
  the second pass to include Redmi Note 7/7 Pro/8 Pro and Redmi 7/7A/8/8A - found missing via a live
  truncation), and POCO X/F/M series; Redmi's huge budget A/numbered-only sub-lines and older Mi Max/Mix
  variants are still not seeded.
- **Samsung**: Galaxy S/Z Fold/Z Flip/Note (2019 onward) plus, since the 2026-09 recall pass, the
  Galaxy A-series (A01 through A73, plus `s`/`e`/`Core` suffix variants and the odd "A2 Core") - see
  `build_samsung_galaxy_a()`. A dedicated wanted-regex (not the generic smartphone cleaner's output as-is)
  was needed: a raw pass over TechAPI's Samsung data also yields regional/carrier "Top Edition" SKUs, a
  Japan-only "WiMAX 2+" variant, a combined "Galaxy A22 2021 / Galaxy A22s" record and a "Galaxy A
  Quantum" one-off, none of which are how a real listing names the phone - checked against the actual
  TechAPI output (62 clean groups picked, 18 rejected) before shipping, not assumed clean. One documented
  simplification: `clean_phone_name()` strips "5G" as a network token everywhere (correct for the
  S/Z/Note flagships, which have no distinct 4G sibling SKU); some A-series models had a genuinely
  different-chipset 5G SKU under the same marketing name, and this pass does not attempt to split that
  back out - a listing naming "5G" still correctly matches the base model, it is just not distinguished
  from the 4G variant as its own catalogue entry.

## Known importer bugs found and fixed during this pass

Two real, silent data-loss bugs were found (each caught by either the id-collision guard added to
`build_seed.py`'s `_build_phone_family` or the seed-integrity/matcher tests in `AneCore.Tests`) and are
worth knowing about if you extend this importer:

1. **"+"-suffixed models silently merged with their base model.** `KnownProductMatcher.Normalize` (the
   C# matcher, not just this Python tooling) stripped `+` as ordinary punctuation, so "Galaxy S21" and
   "Galaxy S21+" normalized to the exact same token sequence and would have been permanently ambiguous to
   match. Fixed in `AneCore/KnownProducts/KnownProductMatcher.cs` by mapping `+` to the word "plus" before
   the rest of normalization runs (so "S21+" and "S21 Plus" both normalize identically, as a bonus). The
   importer's `lib/normalize.py:slugify()` had the same bug independently (used to generate ids) and is
   fixed the same way.
2. **"FE"/"XL"/"GT"/"SE" suffixes stripped as if they were a 2-3 letter region code.** The trailing-noise
   cleaner in `lib/techapi.py:clean_phone_name()` strips real region codes like "US"/"CA"/"JP" from the
   end of a TechAPI name - but that regex is structurally indistinguishable from stripping "FE" (Fan
   Edition) or "XL" (Pixel ... XL), which collapsed "Galaxy S21 FE" into "Galaxy S21" and dropped "Pixel 9
   Pro XL"/"Pixel 10 Pro XL" entirely. Fixed with an explicit protected-suffix list in the same function.

Both were caught, not shipped silently - `build_seed.py` now raises loudly on any id collision between
two differently-named groups instead of letting one clobber the other in the output dict, specifically to
catch the next bug like this early.

## Everyday-alias recall pass (2026-09)

The original hand-curated MacBook/ThinkPad/iPad/Apple Watch/camera/console entries carried only their
formal marketing names ("Apple MacBook Air 13-inch (M2)"), which real shoppers/sellers rarely type in
full - "macbook air m2 13" and "sony a7 iii" both resolved to nothing. `lib/alias_rules.py` adds small,
reusable, structured-data-driven generators (not hand-typed per product) for the everyday forms real
listings/queries actually use:

- `chip_size_aliases` - chip and screen size in either order, with/without "inch"/"zoll" (MacBook, iPad).
- `year_aliases` - purchase-year names ("MacBook Air 2022"), only where a year unambiguously identifies
  one variant (see "Ambiguity policy" below).
- `generation_aliases` / `generation_word_aliases` - "Gen N"/"GN"/"G N" (ThinkPad) and "Nth Gen"/"Gen N"
  (Apple's "(Nth generation)" naming - iPad, and the Apple Watch/SE generations that use it).
- `mark_variants` - roman↔arabic numeral conversion with/without the word "Mark" (cameras: "EOS R6 Mark
  II" ↔ "EOS R6 II" ↔ "EOS R6 2"; also applied to ThinkPad/iPad's own generation markers).

Also added: `KnownProductMatcher.Normalize` now canonicalizes recurring misspellings/localizations found
in the real-title evaluation - German "Serie"/French "Série" → "series", and the space-separated "I
Phone"/"X Box"/"Play Station"/"Mac Book" → their fused catalogue spellings - via one combined regex (see
"Performance" below for why it is one regex, not five). Two new `KnownProductMatcher.AccessoryWords`
entries ("akku" German battery, "schutzglas" German screen-protector glass) were found missing during
this pass's evaluation re-run.

### Ambiguity policy

A chip/generation can span more than one screen size or generation number - "MacBook Air M2" (13-inch and
15-inch), "ThinkPad T14" (Gen 2-5), "iPad Air M2" (11-inch and 13-inch). Two designs were considered:

1. **A new "family" KnownProduct** that the specific variants are siblings of, so a bare query resolves to
   the family and (per the task brief) AneApi's own zero-hit fallback
   (`KnownProductQueryBuilder.ShouldFallbackToWildcardSearch`) would catch the family's necessarily-empty
   exact brand/model query and re-run as a plain wildcard search, surfacing every variant.
2. **Default the bare alias to the smaller/base variant** (13-inch over 15-inch, the lower generation
   number's newer sibling over the rest) - no new catalogue rows, no new ids for AneNotifier's Cassandra
   store to seed, no risk of AneApi's `ComputeSiblingExcludeTerms` learning to treat the size-suffixed
   variant aliases as "sibling models to exclude" for the family entry (which would need an AneApi change
   to fix, and none was made per the task brief).

**Chosen: option 2**, the smaller code/data footprint, because option 1's only real advantage (the bare
query surfacing every variant via search-side fallback) already happens for free under option 2 too: a
title/query that also states the size/generation always resolves to the *exact* variant regardless of the
default, because that variant's alias is longer and "longest alias wins" in `KnownProductMatcher.Match` -
the default only ever applies to a genuinely bare query. The trade-off is real and is stated plainly: a
bare "MacBook Air M2" *search* narrows to the 13-inch model's own listings rather than surfacing both
sizes (unlike option 1's fallback-to-wildcard behaviour) - this is the same class of "pick the more likely
interpretation" choice a search box makes elsewhere, not a new one. **If broader default-variant
correctness for bare family searches becomes important, AneApi would need `ComputeSiblingExcludeTerms`
taught to distinguish "this alias only differs by a verified attribute already covered by
`possibleAttributes` (screen size, generation)" from "this is a genuinely different sibling model" - see
that method's doc in `AneApi/Products/KnownProductQueryBuilder.cs`.** ThinkPad's default picks the latest
generation (a fact, not a sales-volume guess this pass has no data for); MacBook/iPad's default picks the
smaller/base screen size (also the higher-volume configuration in the resold market for both lines).
See `AneCore.Tests/KnownProductMatcherRealCatalogTests.cs`'s `Ambiguity_*` tests for both directions
(bare-family-query default, and exact-variant-title override).

### Performance

Adding ~900 new aliases (1,886 → ~2,800 across the whole catalogue) measurably regressed
`KnownProductMatcher`'s one-time index-build cost - not primarily from the extra `Normalize()` calls
(cheap, ~2.5µs each), but from constructing more `Regex` objects: the first version of the spelling-variant
rule used five separate `new Regex(..., RegexOptions.Compiled)` static fields, each paying its own
one-time MSIL-JIT-compile cost inside the very first `Normalize()` call of the process - i.e. squarely
inside `KnownProductMatcher`'s own construction. Fixed by combining them into one regex + a
`MatchEvaluator` lookup, and dropping `RegexOptions.Compiled` for it (these patterns run once per
`Normalize()` call, never in a tight loop, so Compiled's construction-time cost isn't worth paying). The
camera alias generator was also trimmed of brand-prefixed duplicates of already-bare aliases (e.g. both
"A7 III" and "Sony A7 III" as separate generated aliases) - redundant, since `KnownProductMatcher.Match`
scans every token position in a title, not just position 0, so a bare "A7 III" alias already matches
"Sony A7 III ..." without needing a brand-prefixed duplicate.

Measured after both fixes (`tools/eval-runner`, full 959-product catalogue, this pass's dev machine under
heavy concurrent load - see the task's final report for less noisy numbers from repeated in-process
construction): matcher index build 45-90ms cold (first construction in a fresh process - a one-time JIT/
regex-construction tax paid once per process lifetime, not per periodic catalogue refresh) but 13-24ms
warm (steady-state, i.e. every rebuild after the first, which is what recurs every few minutes in
production - within the 10-40ms target); per-title match time 0.035-0.07ms (target: well under 0.2ms);
10,000 `Match` calls 65-180ms (target: <2s).

## Second pass (live-listing audit follow-up)

A follow-up audit of live listings found more missing families and two remaining recall gaps. Added:

- **New brand/category files**: `oneplus.json` (36 entries, TechAPI-driven, same discipline as
  `build_samsung_galaxy_a` - 36 clean groups picked, 34 regional/edition variants rejected),
  `apple-iphones-additional.json` (21 entries: iPhone 6/6s/7/8 incl. Plus, iPhone SE 1st/2nd/3rd
  generation, X/XR/XS/XS Max, the 17 line, and iPhone 18 Pro/Pro Max - storage/colour for the newest two
  models verified live via WebSearch/WebFetch against Apple's own newsroom post, since they launched
  during this pass's working date; the standard iPhone 18/18e/second-generation iPhone Air were verified
  **not yet released** - Apple deviated from its usual single-September-launch cadence this cycle - and
  are deliberately not included), `apple-desktops.json` (7: iMac 24" M1/M3/M4, Mac mini M2/M2 Pro/M4/M4
  Pro), `meta-quest.json` (4, storage tiers verified live), `microsoft-surface.json` (9, hand-curated -
  TechAPI's coverage is good (24/30, 14/25 verified) but the underlying names carry per-SKU region codes
  the same way the A-series did, with no simple wanted-regex to clean them, so this one stayed
  hand-curated rather than mechanical), `dell.json` (9: XPS 13/15/17 kept generation-less since Dell's own
  marketing reuses the bare name across years, plus 6 well-known recent Latitude 5000/7000-series codes).
- **Extended existing files**: `gpu.json` (+13, GTX 900/1000 series), `cameras.json` (+4, newer Sony
  bodies), `headphones.json` (+3, Sony WH-1000XM4/XM5 + Bose QuietComfort 45), `xiaomi.json` (+7, Redmi
  Note 7/7 Pro/8 Pro + Redmi 7/7A/8/8A via the widened min_year).
- **Multi-language generation notations**: `alias_rules.generation_word_aliases` widened from 4 forms to
  11 explicit (not a full cross-product - see its docstring) (number-form, word-form) pairs covering
  German ("9. Generation"/"9. Gen"), English ("9th Gen"/"Gen 9"/"9th Generation"), French ("9e"/"9ème
  génération"), Italian ("9a generazione"/bare-number "9 generazione"), and Dutch ("9e generatie"). Also
  added a "plain iPad only" bare-number/year policy (`build_ipad`) and AirPods' own bare-number form
  (`build_airpods`) for the two lines where a bare number is unambiguous.
- **Twin-key attribute bug** (`KnownProductAttributeConstraint.Apply`): fixed to drop/validate the raw
  `storage_gb`/`ram_gb`/`screen_size_inch` keys AneNotifier's extractor writes alongside the formatted
  `storage_size`/`ram_size`/`screen_size` ones, consistently in both directions - see that file's own
  doc comment.

**A real false positive found and fixed during this pass's own evaluation re-run**: OnePlus's numbered
flagship line has no distinctive product-line word once the brand is stripped (unlike Samsung's "Galaxy"/
Xiaomi's "Redmi"), so an early version of `build_oneplus` (via `clean_phone_name` stripping "OnePlus" the
same way it strips "Samsung"/"Google"/"Xiaomi"/"Apple") produced a dangerously generic bare alias like
"10 Pro"/"Open" - confirmed as real false positives ("Xiaomi Mi Note 10 Pro" matched `oneplus-10-pro`,
"Bose Ultra Open Earbuds" matched `oneplus-open`). Fixed at the root: `clean_phone_name` no longer strips
"OnePlus" at all, and `_build_phone_family`/`phone_aliases` gained a `full_phone_name` helper that avoids
double-prefixing when a brand's own cleaned name already starts with the brand word (mirroring the guard
already used by `build_apple_watch`/`build_airpods`) - every OnePlus alias now includes the brand word.

**Coverage gaps still open after this pass**: Meta Quest Pro's exact discontinuation-era pricing/regional
SKUs are not modelled (single 256GB entry only); Microsoft Surface/Dell storage and RAM are left free
(configure-to-order, same as ThinkPad); Dell's XPS line has no generation/model-code granularity; no
Google Pixel Watch, Fairphone, or Nothing Phone coverage was added (not requested this pass).

## Exact-model expansion (2026-10-23)

`expand_seed.py` adds complete source model names beyond the original caps, while preserving every
original seed row and its curated aliases. Input is pinned to docyx/pc-part-dataset commit
`c52a04ca9465c83997ed335f7767b09a2005dd26`, with per-file SHA256 checks in the script. To reproduce:

```bash
mkdir -p /tmp/ane-catalog-expand
for category in monitor motherboard cpu internal-hard-drive memory headphones cpu-cooler; do
  curl --fail --silent --show-error \
    "https://raw.githubusercontent.com/docyx/pc-part-dataset/c52a04ca9465c83997ed335f7767b09a2005dd26/data/json/$category.json" \
    -o "/tmp/ane-catalog-expand/pcpp-$category.json"
done
python3 tools/catalog-import/expand_seed.py --raw-dir /tmp/ane-catalog-expand
python3 -m unittest discover -s tools/catalog-import -p 'test_*.py'
dotnet test AneCore.Tests/AneCore.Tests.csproj --filter FullyQualifiedName~KnownProduct
```

Run from the AneCore repository. The importer ignores previous copies of the files being regenerated,
so successive runs produce byte-identical files. Run this after `build_seed.py` when rebuilding the
original catalogue. No upstream requests happen during production startup.

To regenerate the monitor files alone, run
`python3 tools/catalog-import/expand_seed.py --raw-dir /tmp/ane-catalog-expand --only monitor`.
The same pinned monitor snapshot fills missing resolution, refresh rate and panel type on existing
models when the screen size matches and all rows for the source name agree on the field. These
singleton facts are marked in `implied_attributes`. The AOC 27G4XE resolution is omitted because
the snapshot conflicts with [AOC's specification](https://www.aoc.com/uk/gaming/monitors/27g4xe).

| Category | Original | Added | Total |
| --- | ---: | ---: | ---: |
| Monitors | 150 | 4,538 | 4,688 |
| Motherboards | 30 | 4,818 | 4,848 |
| Headphones | 43 | 1,176 | 1,219 |
| Entire catalogue | 1,074 | 10,534 | 11,608 |

Every addition uses its complete source name as its only alias. There are no brandless chipset aliases
or generated size/capacity combinations. Malformed rows repeating their brand are omitted. Names
without model numbers are omitted because they often identify an umbrella range (LG UltraGear, HP OMEN). A name with conflicting identifying specifications
is also omitted: 63 monitor names (screen size/resolution/refresh rate), one motherboard name
(socket/form factor), and 23 headphone names (wireless/microphone/type/enclosure). These are conservative
omissions, including possible source rounding errors. Headphones require an explicit `microphone: false`;
headsets need their own category/guard treatment. Model existence is source-backed, while independent
manufacturer verification and resale popularity are not asserted for every source record.

Existing categories and stable ids are retained. Full source names improve exact-model coverage;
marketing words inserted into a different source spelling can still fall back to rule extraction
(e.g. source `Dell U2723QE`, seller `Dell UltraSharp U2723QE`). The expansion does not guess aliases.
Each added model is checked against the complete C# matcher for identity, including sibling variants;
umbrella families, accessories and complete PC systems have explicit negative regressions.

Production startup automatically applies the changed seed hash through `SeedKnownProductsAsync`.
This seeds matcher records and repairs metadata for already existing exact product ids; it does not
move historical listings out of old rule-created groups. A reviewed regroup dry run/apply is needed
to backfill those listings. Existing operator-created known-product rows remain protected by seeding.

Validation on 2026-10-23 checked every added model against the full matcher. The stored 500-listing
auction audit kept all 189 existing matches unchanged. The earlier 1,286 public-title sample gained
one correct match (`Lenovo Q24h-10`); its other identities were unchanged. These samples establish
precision preservation on those titles, not a population-wide recall gain. In a local Debug run the
11,608-product index built in 708 ms; 10,000 matches took 377 ms for an iPhone title, 1,808 ms for an MSI
board, 1,622 ms for an Asus board and 202 ms for a Dell monitor. Index construction happens once per
catalogue refresh, while listing processing reuses that index.


## CPU, storage and RAM follow-up (2026-10-24)

The same pinned docyx snapshot now supplies `cpu-expanded.json` (+772), `storage-expanded.json`
(+1,405) and `ram-expanded.json` (+2,016). Total catalogue size is 15,801. All 11,608 prior rows,
including ids, aliases and attributes, remain byte-identical. The command above regenerates these
expansion files, and the input hashes protect the original retrieved bytes.

CPU names are deduplicated across tray/boxed rows only when core count, clocks, microarchitecture,
TDP and graphics agree (961 distinct names, 189 already covered). Storage names must agree on drive
type, interface and form factor; 113 conflicting names are omitted. Capacities actually listed for an
accepted storage model become its `storage_size` options. No new capacity/model combinations are
invented. RAM names must contain a model number *before* the trailing capacity, and all rows for the
name must agree on DDR generation/speed, module count/capacity and CAS latency (184 conflicting names
omitted). The source module configuration supplies `ram_size`. RAM umbrella names such as
`Corsair Vengeance 32 GB` remain omitted even when the snapshot happens to list only one speed.
Full model names remain the sole aliases; no short numeric CPU aliases or board-partner GPU splits
are introduced. These source checks prevent demonstrated conflations, but cannot prove upstream
completeness or manufacturer accuracy. Capacity constraints reflect this snapshot, not an assertion
that no other configuration exists.

The stored 500-title auction sample retains its 189 matches. Extending CPUs exposed complete-system
and motherboard/CPU-bundle titles containing only one recognized part. The matcher now rejects an
explicit system phrase before that part and a motherboard/CPU ` + ` bundle. Plain Desktop/PC
compatibility wording after a CPU model remains valid, as does the existing `Rechner Upgrade` case.

Against the original 11,608-row catalogue and matcher, the older 1,286-title sample drops from 154
to 150 matches: exactly four explicit Gaming PC titles lose incorrect component identities. No
other stored title changes identity. With the fixed matcher applied to both catalogues, all 1,786
stored titles have identical results; these samples demonstrate preservation and the container fix,
not measured recall improvement for the new CPU/storage/RAM models.

## CPU cooler expansion (2026-11-29)

`cpu-coolers-expanded.json` adds 1,733 exact model identities from the pinned `cpu-cooler.json`
snapshot. Of 2,851 source rows, 286 normalized model names were omitted because their source rows
disagree on color, fan speed, noise level, or size. Model names require a number and are checked
against the existing catalogue's IDs and aliases, including other expansion files. The full source
name is the sole alias. Published specs are used to check identity, and the seed imports the model
identity and the existing `Computer-Kühlkomponenten` category.

To regenerate only this seed, keep the pinned `pcpp-cpu-cooler.json` from the download above and run
`python3 tools/catalog-import/expand_seed.py --raw-dir /tmp/ane-catalog-expand --only cpu-cooler`.


## Camera and GPU family expansion (2026-10-24)

`expand_families.py` preserves all existing seeds, including `expand_seed.py` outputs, and adds
missing GPU chipset families and exact camera names in two separate `*-expanded.json` files.
GPU names use the original importer's capacity/LHR family grouping; cameras require a reviewed
camera manufacturer and a numeric model identifier. The camera dataset also includes Nokia phones,
which are deliberately excluded. No unbranded camera aliases or inferred attribute options are added.
Both fixed source inputs are verified by SHA256 before any output is written. To regenerate after
the preceding exact-model expansion:

```bash
mkdir -p /tmp/ane-catalog-expand
curl --fail --location \
  'https://raw.githubusercontent.com/docyx/pc-part-dataset/c52a04ca9465c83997ed335f7767b09a2005dd26/data/json/video-card.json' \
  -o /tmp/ane-catalog-expand/pcpp-video-card.json
curl --fail --location \
  'https://raw.githubusercontent.com/leavestylecode/CameraDatabase/374a630bac7847f851b3746e82aa528262ef0b5c/data/camera_data.csv' \
  -o /tmp/ane-catalog-expand/camera_data.csv
python3 tools/catalog-import/expand_families.py --raw-dir /tmp/ane-catalog-expand
python3 -m unittest discover -s tools/catalog-import -p 'test_*.py'
dotnet test AneCore.Tests/AneCore.Tests.csproj --filter 'FullyQualifiedName~KnownProduct'
```

This pass adds 278 GPU chipset families and 2,812 digital camera models (15,801 → 18,891 total).
The previous capped-camera/consumer-GPU coverage notes above describe the original seed files;
these additive files broaden those families without rewriting their curated entries.

A follow-up adds 219 numeric regional aliases from the pinned camera source's explicit
`Also known as` field to 139 new camera rows, preserving the 18,891 identities. Only full
brand-plus-model aliases are emitted; only the source's trailing `(US)`/`(Japan)` country labels
are removed. Conflicts with existing names or another source row's primary/alternate aliases
are omitted. No regional equivalences are inferred from matching specifications.

### LEGO identity import (2026-10 round 2)

`expand_lego.py` writes only `lego-sets.json` and leaves previous seed files unchanged.
It requires Python 3 and `7z`. Download the fixed historical archive and retain the current
set-list snapshot (its rolling URL will change; the importer intentionally rejects changed bytes):

```sh
curl -L --fail https://joncraton.org/files/lego_sets_20140302.7z -o lego_sets_20140302.7z
curl -L --fail https://cdn.rebrickable.com/media/downloads/sets.csv.gz -o sets.csv.gz
python3 tools/catalog-import/expand_lego.py --archive lego_sets_20140302.7z --current-sets sets.csv.gz
```

Inputs are SHA-256 pinned in the script. The 2014 archive has an explicit owner-authorized
CC BY-SA 3.0 grant (see seed attribution); only its numeric identities are imported. The
current CSV contributes only a veto for reused printed numbers. Rows with multiple editions,
non-numeric/short/long codes, leading zeros or empty inventories are excluded. No suffix such as
`-1` is silently conflated with another edition. Historical names remain `LEGO Set <number>`;
four modern names are individually verified against the official pages linked in attribution.

Result: 5,630 LEGO identities (5,626 historical + 4 official), taking the expanded catalogue
from 18,891 to 24,521. Aliases require LEGO and an exact printed number; no bare-number or
name-only aliases. Manual, box, partial, custom-build and multiple-code offers are held out
of the known-product fast path for ordinary extraction to retain their scope.

No vinyl title/artist seed is added: these identify recordings or albums, not an exact pressing.
Vinyl crawling and extraction can proceed without guessing country/year/format/label editions.

### Current official LEGO identities (2026-10-25)

`expand_lego_official.py` adds 1,618 modern identities from the official US product sitemap,
bringing LEGO coverage to 7,248 sets. Both inputs are SHA-256 pinned. The existing Rebrickable
snapshot is only a reused-number veto; its names and metadata are not imported. Unknown or
reused numbers, multiple official URLs, merchandise codes, and identities already in other seed
files are excluded. Names stay `LEGO <number>` so a catalogue expansion preserves existing
text-derived page identities; product URL slugs are not treated as display names.

```sh
curl -L --fail https://www.lego.com/sitemap-productPage-en-US0.xml -o lego-products-en-US.xml
python3 tools/catalog-import/expand_lego_official.py --sitemap lego-products-en-US.xml --current-sets sets.csv.gz
python3 -m unittest discover -s tools/catalog-import -p 'test_expand_lego_official.py'
```

The rolling sitemap URL may change; retain the reviewed bytes for reproducible regeneration.

### Retired LEGO resale themes (2026-10-28, R40)

`lego-resale-instructions.json` fills 186 selected retired-set gaps using individually
reviewed official LEGO instruction panels: 151 Ninjago, 19 Chima and 16 Disney sets,
including Frozen. The catalogue now has 27,108 rows, including 7,632 LEGO sets;
all earlier seed files remain unchanged. Per-set names, printed numbers, age panels and
primary source URLs live in `proofs/lego-resale-instructions-2026-10-28-r40.json`.

```sh
python3 tools/catalog-import/expand_lego_resale.py
python3 tools/catalog-import/expand_lego_resale.py --check
```

The generator requires no network and rejects ID/normalized-alias conflicts with any other
seed file. Aliases always retain LEGO and the printed number, including when two numbered
sets share a name. No unnumbered theme offer is assigned a guessed identity. The matcher
regressions cover every new body, repeated names, instruction/box/partial offers, lots,
compatible scopes and accessory words inside versus outside official names. Minimum age
comes from the explicit age-panel lower bound; no edition, language, package or completeness
facts are inferred. Unavailable official pages are omitted, not filled from number ranges.

### Retired LEGO City, Technic and trains (2026-10-29, R41)

`lego-city-technic-instructions.json` adds 122 absent numbered sets from individually
reviewed official instruction panels, including Emerald Night, Winter Holiday Train,
Crocodile Locomotive, City passenger/cargo trains and Technic construction vehicles.
The expanded catalogue contains 27,230 rows, including 7,754 LEGO identities; all 44
previous JSON seed files remain byte-identical. Exact headings, number/age panels and
individual primary URLs are recorded in `proofs/lego-city-technic-instructions-2026-10-29-r41.json`.

```sh
python3 tools/catalog-import/expand_lego_city_technic.py
python3 tools/catalog-import/expand_lego_city_technic.py --check
```

This offline generator checks the proof shape and rejects cross-file IDs and normalized
alias collisions. Only set number and the explicit panel's minimum recommended age are
attributes. All three aliases require LEGO and the complete printed number; the official
name is included only in a number-anchored alias. Repeated names remain separate sets,
and unnumbered names remain unspecific. Existing instruction, box, partial, compatible,
custom-build and multiple-code offer exclusions remain in effect. No GTIN, production
year, edition, package contents, completeness or compatibility is inferred. Source-panel
piece counts remain evidence only. Unavailable pages 42085, 60070 and 60094 are omitted;
this is a selected supplement, not a complete theme enumeration. Web-tool evidence may
use indexed/cached pages; no fresh origin HTTP200 is claimed.

### LEGO Friends identity headers (2026-10-29, R48)

`expand_lego_friends_retired.py` adds 141 distinct missing printed identities from
70 official instruction panels and 71 official product headers. The expanded catalogue
has 27,526 products, including 7,895 LEGO identities; all 47 previous seed JSON files
remain byte-identical.

```sh
python3 tools/catalog-import/expand_lego_friends_retired.py
python3 tools/catalog-import/expand_lego_friends_retired.py --check
```

The importer validates the official English URL, heading and exact printed-number
evidence, then rejects duplicate IDs and cross-file normalized alias collisions.
Only `set_number` is an attribute; panel ages and piece counts are evidence only.
All four aliases retain LEGO plus the full number, including theme/name forms.
Canonical names stay `LEGO <number>`; no unnumbered identity, locale-edition clone,
GTIN, age, year, fit, inventory or offer completeness is inferred. Body descriptions
and cross-product recommendations are not identity sources. The existing LEGO intake,
catalogue loader and offer boundaries apply; no new vertical is introduced.


### LEGO Creator instruction identities (2026-11-05, R57)

`expand_lego_creator_instructions.py` adds 60 missing Creator 310xx printed set
identities from reviewed official instruction headers. The pinned proof is
`proofs/lego-creator-instructions-2026-11-05-r57.json`; 13 incomplete public
retrievals are omitted, with no claim those sets do not exist. Indexed/cached
web evidence does not establish a fresh origin HTTP200 or complete theme coverage.

```sh
python3 tools/catalog-import/expand_lego_creator_instructions.py
python3 tools/catalog-import/expand_lego_creator_instructions.py --check
```

The importer uses the existing catalogue helpers and rejects existing set numbers,
LEGO models, duplicate IDs and cross-file normalized alias collisions. Re-running
excludes only its own output file. Canonical names remain `LEGO <number>`; all
three aliases include LEGO and the complete number. Only `set_number` is an
attribute: no instruction year, age, piece count, edition, availability, completeness
or condition is inferred. Identical official headings, such as Propeller Plane
31047 and 31099, remain different numbered identities. Existing intake and offer
eligibility policies are unchanged. The catalogue now has 27,586 products,
including 7,955 LEGO identities; all 48 previous seed JSON files remain unchanged.


### LEGO Star Wars instruction identities (2026-11-05, R61)

`expand_lego_star_wars_instructions.py` adds 139 missing 75000–75299 printed set
identities from official LEGO instruction headers pinned in
`proofs/lego-star-wars-instructions-2026-11-05-r61.json`. Eleven unresolved public
retrievals are omitted; this is not a complete theme inventory or a fresh origin
HTTP200 guarantee. Repeat offline with:

```sh
python3 tools/catalog-import/expand_lego_star_wars_instructions.py
python3 tools/catalog-import/expand_lego_star_wars_instructions.py --check
```

The existing helper and official-instructions importer pattern checks all other
seeds for set numbers, LEGO models, IDs and normalized alias collisions. Only its
own output is excluded on rerun. Canonical names remain `LEGO <number>` and all
three aliases contain LEGO plus the complete number; repeated official headings
remain distinct numbered products. Only `set_number` is asserted: instruction
years, ages and piece counts remain proof rather than release/edition/completeness
metadata. Existing intake and offer eligibility stay unchanged. The combined
catalogue contains 27,725 products, including 8,094 LEGO identities; all 49 previous
seed JSON files, including R57 Creator, remain byte-identical.


### Additional LEGO Star Wars instruction identities (2026-11-05)

`expand_lego_star_wars_additional_instructions.py` adds 147 missing printed sets
75215–75405 from official LEGO instruction H1 and printed-number panels pinned in
`proofs/lego-star-wars-additional-instructions-2026-11-05.json`. Every shortlisted
identity was verified; this is not a complete theme inventory or a fresh origin
HTTP200 guarantee. Rebuild offline with:

```sh
python3 tools/catalog-import/expand_lego_star_wars_additional_instructions.py
python3 tools/catalog-import/expand_lego_star_wars_additional_instructions.py --check
```

The importer checks every other seed for printed numbers, LEGO models, IDs and
normalized alias collisions, excluding only its own output on rerun. Canonical
names remain `LEGO <number>`; all three aliases contain LEGO and the full number.
Official heading wording, including an explicit anniversary or calendar year,
is retained only in the numbered alias: no year/edition attribute is inferred.
Only `set_number` is asserted. Repeated headings remain distinct printed sets;
existing intake and offer eligibility rules are unchanged. The catalogue totals
27,872 products and 8,241 LEGO identities; all 50 previous seed JSON files remain
byte-identical, including the earlier Creator and Star Wars batches.

### Additional LEGO Technic instruction identities (2026-11-05)

13 identities absent from all seeds at `58ee292` are backed by exact official LEGO
instruction panels in `proofs/lego-technic-additional-instructions-2026-11-05.json`.
Run `python3 tools/catalog-import/expand_lego_technic_additional_instructions.py --check`
to verify regeneration and reject existing numbers/models or normalized alias collisions.
Only `set_number` is imported; inaccessible or theme-ambiguous panels are omitted.

### LEGO parts, colours and element ids (2026-11-20)

`import_lego_parts.py` builds `KnownProducts/LegoPartInfo.json` (read by `KnownLegoParts`) for single-part pages. Like
`LegoSetInfo.json` it is not a seed file and never feeds catalogue ids, aliases or matching.

```sh
for f in parts colors elements part_categories sets; do
  curl -L --fail https://cdn.rebrickable.com/media/downloads/$f.csv.gz -o "$RAW/$f.csv.gz"
done
python3 -I tools/catalog-import/import_lego_parts.py --parts "$RAW/parts.csv.gz" --colors "$RAW/colors.csv.gz" \
  --elements "$RAW/elements.csv.gz" --categories "$RAW/part_categories.csv.gz" --sets "$RAW/sets.csv.gz"
python3 -m unittest discover -s tools/catalog-import -p 'test_import_lego_parts.py'
```

Only plain moulds are imported (`3001`, `3069b`: digits, optional letter, digits; at least four characters, no leading zero,
no `x`), never prints or patterns (`pr`, `pat` suffixes): a print is its own item. Sticker sheets, whole "Minifigs" bodies and
cardboard/paper are dropped. A part number that is also the base number of any Rebrickable set is flagged (2,597 of 11,933, e.g.
3001 and 3023); the Notifier then needs a part word or the part's size in the title. Element ids (6-7 digits) map to part and
colour; ids shared with a set or part number are dropped (70,156 kept). Colour phrases in seven languages, the ambiguous colour
words (plain grey/brown/pink words, "dark green", modifiers such as trans or metallic) and the part-name search words are reviewed
in `lego_part_glossary.tsv`; the importer refuses a glossary colour whose Rebrickable name differs. Output 2.37 MB raw, 0.64 MB
gzipped (2026-11-20 snapshot).
