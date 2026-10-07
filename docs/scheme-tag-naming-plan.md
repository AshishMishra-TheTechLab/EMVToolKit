# Scheme-aware tag naming — plan of action

Date: 2026-09-15
Scope: TLV_Parser (Parser tab, Compare, Data Validator)

## Status (2026-09-15)

Implemented: layered catalogue (`TagCatalog/*.json` + `TagCatalog.cs`),
scheme binding in `schemes.json`, two-pass parse with RID auto-detect
from 4F / 84, scheme dropdown (Auto default) and status-bar label on the
Parser tab, `kind`-driven decoding, and 14 xUnit tests in
`TLV_Parser.Tests`. Compare and Data Validator do not use the parser, so
no change was needed there.

Outstanding: `visa.json` needs verification against a Visa perso XML;
`jaywan.json` and `himyan.json` are empty stubs; the XML extractor tool
(step 3) is not written yet.

## 1. Problem statement

The Parser tab resolves every tag name from one static dictionary
(`EmvTlvParser._tagNames`). EMV Book 3 tags (4F, 50, 5A, 9Fxx ...) are
universal, but the proprietary range (C0–DF, DFxx) is defined by each
scheme. The current table uses M/Chip Advance names for that range
(accumulators, counters, PayPass CIACs). Those names are shown for every
scheme, so Maal, Jaywan, Himyan and Visa data are all mislabelled.

Diff of the Maal profile (DHOFAR TEST MAAL DEBIT GFCX14) against the
current dictionary:

| Result | Count | Meaning |
|---|---|---|
| Same | 29 | Standard EMV tags, name already correct |
| Different name | ~30 unique tags | Proprietary tags where the Maal meaning differs |
| Missing | 12 | Tags not in the dictionary at all |

Examples of collisions (same tag, different meaning):

| Tag | Current label (M/Chip) | Maal label |
|---|---|---|
| C4 | Card Issuer Action Code - Offline | Default Contact Profile |
| C8 | CRM Country Code | Default TTPI |
| C9 | CRM Currency Code | Application Contactless Usage |
| CA | Accumulator 1 Lower Limit | Previous Transaction History |
| CB | Accumulator 1 Upper Limit | CRM Country Code |
| CD | CIAC (PayPass) - Default | CRM Currency Code |
| DF15 | Accumulator 2 Control (Contactless) | CIAC Denial |
| DF1E | Counter 2 Control (Contactless) | Derivation Key Index |
| DF30 | Interface Enabling Switch | Application Transaction Counter Limit |

A second defect follows from the first: `EmvTagConfig.CountryTags`
lists C8, so the parser decodes C8 as an ISO country code for every
scheme. For Maal the TTPI value gets a bogus country name appended.

Note: the labels the tool shows today for "Visa" are not Visa names
either. They are M/Chip names applied to everyone. A verified Visa
(VIS/VSDC) proprietary table is needed as well, not only a Maal one.

## 2. Design

### 2.1 Layered tag catalogue (data, not code)

Replace the hard-coded dictionary with JSON next to the exe:

```
TagCatalog/
  common.json        EMV Book 3 / universal tags (owned by nobody)
  visa.json          Visa proprietary tags (VIS / VSDC / qVSDC)
  mastercard.json    M/Chip Advance proprietary tags (today's table)
  maal.json          Maal proprietary tags (from the appendix below)
  jaywan.json        Jaywan (to be sourced)
  himyan.json        Himyan (to be sourced)
```

Entry shape (same for every file):

```json
{ "tag": "C8", "name": "Default TTPI", "kind": "binary",
  "interface": "any", "aliases": [] }
```

`kind` drives value decoding and replaces the global
CountryTags / CurrencyTags / AsciiTags / DateTags / PanTags lists:
`country | currency | ascii | date | pan | binary | dol | template`.
Because `kind` lives on the scheme entry, C8 is a country code only
in the Mastercard file, and TTPI (binary) in the Maal file.

`schemes.json` gains a `catalog` field so a scheme is bound to its file:

```json
{ "name": "Maal", "rid": "A000000941", "catalog": "maal.json" }
```

### 2.2 Resolution order

```
scheme file  ->  common.json  ->  raw hex tag
```

Proprietary tags with no entry in the selected scheme file are shown as
`DF4D (scheme-specific, unnamed)` rather than borrowing another
scheme's name. Borrowing is what causes the current confusion.

### 2.3 Scheme selection on the Parser tab

- Add a scheme dropdown to `Form1`, populated from `schemes.json`
  exactly as `CaCreatorForm` and `IpkSigningForm` already do.
- Default is **Auto**: after parsing, look for tag 4F / 84 and match
  the RID prefix against `schemes.json`. Show the detected scheme in a
  status label. Manual selection overrides auto.
- No match: fall back to `common.json` only, with the "scheme-specific"
  marker for proprietary tags. Never silently pick a scheme.
- The chosen scheme is stored on the parse result so Compare and
  Data Validator label consistently. Compare of two profiles from
  different schemes labels each side with its own catalogue.

### 2.4 Parser API change

- `EmvTlvParser.GetTagName(tag)` becomes
  `GetTagName(tag, SchemeContext)`.
- `EnrichValue(tag, value)` reads `kind` from the resolved entry
  instead of the global tag lists.
- `EmvTagConfig.json` stays supported as a fallback for one release,
  then is removed. `SpecialDGIs` stays where it is (it is not
  scheme-specific in practice).

### 2.5 Interface variants

The Maal XML duplicates several tags with a `(qVSDC)` suffix
(4F, 50, 82, 87, 9F11, 9F12, 9F38, 9F46, 5F2D, D8). That is the same
tag on the contactless interface, not a different name. The catalogue
keeps one base name; the DGI already tells the reader which interface
the instance belongs to. Do not import the suffixed variants as
separate entries.

## 3. Work breakdown

| # | Step | Output | Depends on |
|---|---|---|---|
| 1 | Build `common.json` by splitting today's dictionary: EMV Book 3 tags to common, C0–DF and DFxx to `mastercard.json` | 2 JSON files | — |
| 2 | Build `maal.json` from the appendix below (names only, no values from the bank file) | `maal.json` | — |
| 3 | Write a small extractor (`tools/ExtractTagNames`) that turns any perso XML into a catalogue draft, applying the normalisation rules in section 4 | CLI tool | — |
| 4 | Source Visa, Jaywan, Himyan proprietary tag lists from their perso XMLs / specs and run the extractor | 3 JSON files | 3 |
| 5 | Implement `TagCatalog` loader with layered lookup and `SchemeContext` | code | 1, 2 |
| 6 | Refactor `EmvTlvParser` to use it; remove global country/currency lists | code | 5 |
| 7 | Scheme dropdown + RID auto-detect on Parser tab; propagate to Compare and Validator | code | 6 |
| 8 | Unit tests: resolution order, auto-detect, C8 per scheme, no-borrowing rule, `kind`-driven decoding | tests | 6, 7 |
| 9 | Log unknown proprietary tags per scheme to surface catalogue gaps | code | 6 |

Steps 1–4 are data work and can run in parallel with 5–7.

## 4. Normalisation rules for imported XML names

Observed in the Maal file and to be handled by the extractor:

- Strip the `TAG-` prefix from `NAME` (`C8-Default TTPI` becomes `Default TTPI`).
- Drop `(qVSDC)` / `(contactless)` suffixes; keep one entry per tag.
- Prefer `NAME` over `PATH` when they disagree (9F7E PATH says
  "Issuer Action Code - Online", NAME says "Issuer Life Cycle Data").
- Reject entries where the name's tag prefix does not match `TAG`
  (D8 is labelled `94-Application File Locator`; flag for manual review).
- Collapse spelling duplicates (`9F44 Application Currency Exponent`
  vs `9F44-Application Currency Exponent`).
- Entries with no name (DF01) are imported as unnamed and reported.
- Never copy `VALUE`, BIN, IPK index or key material. The source file is
  bank UAT data; only tag/name pairs may enter the repo.

## 5. Risks and open questions

- Visa proprietary names need a verified source. Today's "Visa" labels
  are M/Chip names, so a Visa profile will also change appearance after
  this work, which is correct but should be communicated.
- D8 in the Maal file carries the AFL name; confirm with the Maal
  perso spec whether D8 really is the contactless AFL container.
- DF01 has no name in the file; confirm from the spec.
- Compare form: profiles from different schemes will show different
  labels for the same tag. That is the intended behaviour.

## Appendix A — Maal proprietary tag catalogue draft

Extracted from the Maal profile, normalised per section 4. Standard EMV
tags omitted (they resolve from `common.json`).

| Tag | Name | kind |
|---|---|---|
| C1 | Application Control | binary |
| C4 | Default Contact Profile | binary |
| C8 | Default TTPI | binary |
| C9 | Application Contactless Usage | binary |
| CA | Previous Transaction History | binary |
| CB | CRM Country Code | country |
| CD | CRM Currency Code | currency |
| D3 | Contact PDOL Related Data Length | binary |
| D4 | Contactless PDOL Related Data Length | binary |
| D8 | Application File Locator (contactless) — verify | binary |
| DF01 | (unnamed — verify) | binary |
| DF11 | Currency Conversion Code 1 | binary |
| DF12 | Currency Conversion Code 2 | binary |
| DF13 | Consecutive Offline Transactions Counter | binary |
| DF14 | Cumulative Offline Transaction Amount | binary |
| DF15 | CIAC Denial | binary |
| DF16 | CIAC Default | binary |
| DF17 | CIAC Online | binary |
| DF18 | Lower Cumulative Offline Transaction Amount Limit | binary |
| DF19 | Upper Cumulative Offline Transaction Amount Limit | binary |
| DF1A | Maximum Single Transaction Amount Limit | binary |
| DF1B | Lower Consecutive Offline Transaction Limit | binary |
| DF1C | Upper Consecutive Offline Transaction Limit | binary |
| DF1D | Issuer Application Data Object List | dol |
| DF1E | Derivation Key Index | binary |
| DF1F | Contactless Derivation Key Index | binary |
| DF20 | CIAC CVM | binary |
| DF30 | Application Transaction Counter Limit | binary |
| DF31 | Encrypted PIN Cryptography Failure Limit | binary |
| DF32 | Failed MAC Limit | binary |
| DF33 | Lifetime MAC Limit | binary |
| DF34 | Session MAC Limit | binary |
| DF40 | DDOL Related Data Length | binary |
| DF41 | CDOL2 Related Data Length | binary |
| DF4D | Transaction Log Settings | binary |

Standard tags present in the Maal file that are missing from the
current dictionary and belong in `common.json`: 9F44 (Application
Currency Exponent), 9F48 (ICC Public Key Remainder).

Standard tags where Maal uses a longer spelling of the same thing
(8C, 8D, 8E, 8F, 9F38, 9F4D, 9F7E): keep the common name, add the Maal
spelling as an alias.
