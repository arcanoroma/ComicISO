# ComicISO Format Specification (`.ciso`) — v1.0

This specification and its examples are published under the [MIT License](LICENSE). Anyone may implement the format in an open-source or proprietary reader or editor without using ComicISO code. No payment, registration, or SDK dependency is required. The ComicISO application license does not apply to independent implementations of this format or to users' comic content. Font/artwork licenses remain the responsibility of their respective owners.

Canonical source: [github.com/arcanoroma/ComicISO](https://github.com/arcanoroma/ComicISO/blob/main/docs/FORMAT_SPEC.md). Namespace URIs are identifiers; readers must not fetch them from the network. The MIME identifier is used by this project and is not a claim of IANA registration.

## 1. Overview

**ComicISO** (`.ciso`) is an open container format for multilingual comic books with dynamic text separated from artwork.

- **File extension**: `.ciso`
- **MIME type**: `application/vnd.comiciso+zip`
- **Container**: Standard ZIP archive with UTF-8 filenames.

### ZIP Compression Strategy
To balance compact archive sizes with fast random-access page reading (streaming individual pages without extracting the entire archive):
- `mimetype`: `NoCompression` (stored), written as the very first entry for instant magic-byte identification.
- XML files (`manifest.xml`, `layout.xml`, `locales/*.xml`): `Optimal` (Deflate).
- Fonts (`.ttf`, `.otf`): `Optimal` (`.woff2` uses `Fastest`).
- Pre-compressed images (`.webp`, `.avif`, `.jpg`, `.jpeg`): `Fastest` (`.png` uses `Optimal`).

---

## 2. Archive Structure

```text
comic.ciso
├── mimetype                  # "application/vnd.comiciso+zip" (uncompressed)
├── manifest.xml              # Metadata, available languages, fonts, and page index
├── layout.xml                # Reusable text styles and text region geometries
├── locales/
│   ├── en.xml                # English localized text (+ optional per-language overrides)
│   ├── it.xml                # Italian localized text
│   └── ja.xml                # Japanese localized text
├── pages/
│   ├── 001.webp              # Original artwork (or legacy clean-artwork pages)
│   ├── 002.webp
│   └── ...
└── fonts/
    ├── komika-axis.ttf       # Optional embedded fonts
    └── badaboom.ttf
```

---

## 3. Coordinate System

Each `<page>` in `manifest.xml` declares a logical `width` and `height` (typically the original clean artwork dimensions).
All coordinates and measurements in `layout.xml` (polygons, rectangles, `fontSize`, `padding`, `strokeWidth`) are expressed in this **logical page space**.

Renderers scale the entire coordinate space proportionally to the display viewport or zoom level, ensuring **resolution independence** even if page images are re-encoded at different resolutions.

---

## 4. XML Schemas

### 4.1 `manifest.xml`

```xml
<?xml version="1.0" encoding="utf-8"?>
<comic version="1.0" xmlns="https://comiciso.org/ns/manifest/1.0">
  <metadata>
    <id>550e8400-e29b-41d4-a716-446655440000</id>
    <title>Comic Title</title>
    <series>Series Name</series>
    <issue>1</issue>
    <authors>
      <author role="writer">Writer Name</author>
      <author role="artist">Artist Name</author>
    </authors>
    <publisher>Publisher Name</publisher>
    <year>2026</year>
    <readingDirection>ltr</readingDirection> <!-- ltr | rtl -->
    <defaultLanguage>en</defaultLanguage>
    <coverPage>p001</coverPage>
  </metadata>

  <languages>
    <language code="en" name="English" file="locales/en.xml" />
    <language code="it" name="Italiano" file="locales/it.xml" />
  </languages>

  <fonts>
    <font id="dialogue" family="Komika Axis" file="fonts/komika-axis.ttf" fallback="sans-serif" />
    <font id="sfx" family="Badaboom BB" file="fonts/badaboom.ttf" fallback="sans-serif" />
  </fonts>

  <pages>
    <page id="p001" file="pages/001.webp" width="1600" height="2400" spread="false" />
    <page id="p002" file="pages/002.webp" width="1600" height="2400" spread="false" />
  </pages>
</comic>
```

---

### 4.2 `layout.xml`

Separates **geometry** and **typography styles** from localized text strings.

```xml
<?xml version="1.0" encoding="utf-8"?>
<layout version="1.0" xmlns="https://comiciso.org/ns/layout/1.0">
  <styles>
    <style id="dialogue"
           fontId="dialogue"
           fontSize="34"
           minFontSize="16"
           maxFontSize="44"
           color="#111111"
           align="center"
           verticalAlign="middle"
           lineHeight="1.15"
           letterSpacing="0"
           writingMode="horizontal-tb"
           uppercase="true" />

    <style id="sfx"
           fontId="sfx"
           fontSize="72"
           color="#FF2200"
           strokeColor="#FFFFFF"
           strokeWidth="6"
           align="center"
           verticalAlign="middle"
           writingMode="horizontal-tb" />
  </styles>

  <pages>
    <page id="p001">
      <!-- Polygon bubble for shape-aware word wrapping -->
      <region id="p001-r01" type="speech" style="dialogue" zIndex="1" rotation="0" autoFit="true">
        <shape type="polygon" points="180,140 520,140 560,260 480,380 200,370 140,250" />
        <padding top="12" right="14" bottom="12" left="14" />
      </region>

      <!-- Rectangular caption with optional solid background -->
      <region id="p001-r02" type="caption" style="dialogue" zIndex="2" rotation="0" autoFit="true">
        <shape type="rect" x="80" y="60" width="420" height="110" />
        <background color="#FFF5CC" opacity="1.0" />
        <padding top="10" right="12" bottom="10" left="12" />
      </region>

      <!-- Rotated sound effect (SFX) -->
      <region id="p001-r03" type="sfx" style="sfx" zIndex="3" rotation="-18" autoFit="false">
        <shape type="rect" x="900" y="1200" width="500" height="180" />
      </region>
    </page>
  </pages>
</layout>
```

#### Original artwork and on-the-fly translations

An optional `originalLanguage="it"` attribute on `<region>` declares that its original Italian lettering is already part of the archived page image. The original locale entry is an editable transcription used for translation, not replacement lettering in the original-language view.

For such regions, renderers must leave the image untouched when showing `originalLanguage`. For another language with a non-empty entry, fill the region's shape using its `<background color="..." opacity="1"/>` (sampled from the dominant interior color), then render the prepared translation. Both operations are performed in memory immediately before displaying the page. If a translation is missing or empty, retain the original artwork instead of blanking the balloon. Mixed-language previews resolve this decision separately for each region.

Saving stores the original image bytes, the region's `originalLanguage` and background color, and the locale entries. Do not write a cleaned or translated image back into `pages/`. Regions without `originalLanguage` retain the legacy behavior for comics whose artwork was already cleaned.

#### Supported `<shape>` types
- `rect`: `x`, `y`, `width`, `height`
- `ellipse`: `cx`, `cy`, `rx`, `ry`
- `polygon`: `points="x1,y1 x2,y2 ..."` (ideal for organic speech bubbles)

#### Supported `<region type="...">` values
- `speech`
- `thought`
- `shout`
- `caption`
- `sfx`

---

### 4.3 `locales/{code}.xml`

Stores localized text for a specific BCP-47 language tag (e.g., `en`, `it`, `en-US`, `ja`), plus optional per-language overrides.

```xml
<?xml version="1.0" encoding="utf-8"?>
<locale version="1.0" lang="en" xmlns="https://comiciso.org/ns/locale/1.0">
  <metadata>
    <title>Comic Title</title>
    <translator>Translator Name</translator>
  </metadata>

  <entries>
    <entry regionId="p001-r01">Hey! <b>Watch</b> where you are going!</entry>
    <entry regionId="p001-r02"><i>The next day, in Milan...</i></entry>
    <entry regionId="p001-r03" fontSize="68">BOOM!</entry>
  </entries>
</locale>
```

#### Inline formatting inside `<entry>`
- `<b>...</b>` (bold)
- `<i>...</i>` (italic)
- `<br/>` or newline for explicit line breaks
- `<span color="#RRGGBB" size="..."/>` (optional partial styling)

#### Optional per-language overrides on `<entry>`
Attributes such as `fontId`, `fontSize`, `writingMode`, `rotation`, `offsetX`, and `offsetY` override the default region style from `layout.xml` for that language only.


## 5. Reader interoperability rules

The words MUST, SHOULD and MAY describe the interoperability contract of version 1.0. Container filenames are UTF-8 ZIP entry names using `/`, with no filesystem extraction needed. XML is UTF-8; decimal numbers use `.` without locale grouping. Writers SHOULD put the exact ASCII mimetype first and store it uncompressed. Readers SHOULD tolerate an absent mimetype for legacy packages; if present, its value MUST match. Encryption is outside this version. Readers SHOULD support ZIP Stored and Deflate and MAY support ZIP64.

`manifest.xml` is required. `<pages>` order is reading order, regardless of entry names, page IDs or reading direction. IDs are stable references; reordering a page does not rename its ID or break locale references. Page `width` and `height` MUST be positive logical dimensions. `spread` defaults false. `readingDirection` defaults `ltr`; it controls the presentation of navigation, not the index order. `defaultLanguage` selects the initial declared language. An unavailable requested language should be reported or explicitly replaced according to the host UI; do not silently substitute a translation into original-language artwork.

`layout.xml` MAY be absent (artwork-only comic). Every layout page ID references a manifest page; every locale regionId references a region. A reader SHOULD reject duplicate IDs rather than pick an ambiguous result. Missing style/locale entries SHOULD leave artwork visible. Extra files such as `fonts/licenses/*.txt` MAY be preserved; unknown optional elements/attributes SHOULD be ignored. Unsupported major versions SHOULD be rejected with a clear error. Unknown shape types SHOULD be skipped rather than drawn as an arbitrary rectangle.

### Defaults and typography

| Item | Default |
|---|---|
| region `type`, `zIndex`, `rotation`, `autoFit` | speech, 0, 0 degrees, true |
| region padding | 0 on all sides |
| region background | none; when present: white, opacity 1 |
| style `fontSize`, `color`, `align`, `verticalAlign` | 32, #111111, center, middle |
| style `lineHeight`, `letterSpacing`, `writingMode` | 1.15, 0, horizontal-tb |
| style `uppercase`, `bold`, `italic` | false, false, false |
| locale offsets | 0, 0 in logical page coordinates |

Style `fontId` references a manifest font ID. Embedded font bytes SHOULD be used when supplied, with the declared family/fallback as a substitute if loading fails. `sys:Family Name` is a reference implementation extension for system fonts and is not portable typography. Color notation is `#RRGGBB` (opaque) or `#AARRGGBB`; background opacity multiplies alpha. Font sizes, stroke widths, padding and letter spacing are logical page units. Line height is a multiplier. Text layout SHOULD wrap inside the padded region shape. Auto-fit chooses a font size within optional minFontSize/maxFontSize; differences between text engines and font fallbacks mean exact line breaks can vary.

Apply locale font/size/writing mode/rotation overrides after the referenced style and region settings. Locale rotation overrides region rotation; otherwise use the region rotation. Draw translation text rotated around its shape's center, with offsets applied only to the text placement. A source-artwork mask MUST remain anchored to the original contour, even when translated text is offset or rotated. Fill the untransformed contour before drawing translated text. Render regions in ascending zIndex; equal zIndex retains document order. For `originalLanguage`, compare BCP-47 tags case-insensitively; a base language and a regional tag are distinct unless a host explicitly defines fallback.

Original text transcriptions remain accessible data but MUST NOT be drawn over the original lettering. When a non-original locale entry is missing or whitespace-only, do not erase the original. Legacy regions without `originalLanguage` use the historical clean-artwork behavior: background and locale text are drawn without a source-language suppression rule.

The markup vocabulary is a small rich-text subset, not HTML or executable content. `<b>`, `<i>`, `<br/>` and newlines are the interoperable core. `<span>` partial styling, justify, letter spacing, vertical text shaping and complex-script fidelity vary by reader; the current reference renderer does not guarantee every optional feature. Preserve markup when editing. Do not load remote images, scripts, fonts or external XML entities from locale content.

### Implementation safety

Readers SHOULD prohibit DTD/external entity resolution, bound ZIP expansion and image dimensions, validate references and entry paths, and avoid arbitrary filesystem extraction. Archive names and paths are untrusted input. Never interpret ZIP paths as executable commands. Store original `pages/` image bytes unchanged when an editor saves translations. A viewer can cache composed bitmaps in memory; no translated page image is required in the archive.

### Minimal implementation sequence

1. Open ZIP read-only and parse manifest metadata, languages, fonts and page index.
2. Select a page by its position, decode its artwork, and scale logical coordinates uniformly.
3. If layout exists, find its page ID and selected locale; resolve fonts/styles and ordered regions.
4. For each region, apply the original-language/missing-translation rules above. For an available translation, fill its contour and draw prepared text in memory.
5. Present the composed bitmap, release page resources when appropriate, and close the archive when finished.

The optional [native SDK](../sdk/README.md) implements this using the shared reference renderer and returns standard caller-owned BMP buffers. Independent reader authors are free to choose other ZIP, XML, image and text engines.
