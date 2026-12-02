# ComicISO Format Specification (`.ciso`) — v1.0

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
│   ├── 001.webp              # Clean artwork pages (dialogues erased)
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
