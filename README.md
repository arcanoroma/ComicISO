# ComicISO (`.ciso`)

An open, multilingual comic book container format and cross-platform **.NET 10** ecosystem (**Editor** + **Reader**) that separates artwork from localized dynamic text.

Instead of keeping separate `.cbr`/`.cbz` archives for every language, a single `.ciso` file stores:
- **Original comic pages**, including their untouched lettering
- **Layout & bubble geometry** (`layout.xml`) in resolution-independent page coordinates
- **Editable original transcriptions and translated text layers** (`locales/*.xml`) for any number of languages
- **Embedded fonts** (`fonts/*.ttf`, `.otf`, `.woff2`) for accurate typography

## Download desktop apps

Download [ComicISO 1.1.0 NativeAOT — Editor and Reader](https://github.com/arcanoroma/ComicISO/releases/tag/v1.1.0). Separate packages are provided for Windows x64, Linux x64 and macOS (Intel and Apple Silicon), as native executables. Windows downloads are single `.exe` files; native dependencies are embedded and extracted into a per-user cache at startup. No .NET runtime installation is needed. The Reader also opens CBZ, CBR and PDF directly. The macOS bundles have ad-hoc signatures and are not notarized. See [release notes](docs/RELEASE_NOTES_1.1.0.md) for details.

## Why ComicISO?

- **One file for all languages**: Add a new translation by dropping in a tiny XML file—no re-exporting hundreds of megabytes of images.
- **Crisp vector text at any zoom**: Text is rendered dynamically on every screen size, from smartphones to 4K displays.
- **Better accessibility**: Enables font scaling, dyslexia-friendly font overrides, and future guided panel/TTS reading.
- **Built for translators & creators**: Keep the original artwork intact and prepare translations without image editing. The Reader fills each translated contour with its sampled dominant color and draws the translated text in memory, immediately before displaying the page.

## Native C/C++ SDK and open specification

Build an independent reader using the public [`.ciso` v1.0 specification](docs/FORMAT_SPEC.md), or integrate the [MIT native Windows x64 SDK](sdk/README.md). Its four functions open, read metadata, render an in-memory BMP at a chosen page/language/resolution, and close. See [SDK releases](https://github.com/arcanoroma/ComicISO/releases) for downloadable binaries when published.

## Studio interface and navigation

Editor and Reader share a dark Inter/Lucide interface, rounded panels, slate surfaces, blue/cyan/purple accents, acrylic where supported, and working close/minimize/maximize controls. The desktop window can be dragged by its header and resized at its edges.

The Reader initially fits the complete page; the center footer button switches to full width. **Ctrl + mouse wheel** zooms the comic in both applications. At the bottom/top of a page, a few deliberate additional wheel ticks turn to the next page at its top or the previous page at its bottom. An edge indicator shows the resistance. The rest of the same wheel gesture is absorbed at that position: pause for at least 250 ms before scrolling again. This applies only to the comic viewport, leaving page cards and inspector scrolling independent.

## Architecture

Built with **.NET 10**, **Avalonia UI 12**, **SkiaSharp 4**, and **ONNX Runtime**:

```text
ComicISO/
├── .github/workflows/
│   └── ci.yml                  # Cross-platform CI (Windows, macOS, Linux)
├── docs/
│   ├── FORMAT_SPEC.md          # Full .ciso v1.0 format specification
│   └── PLATFORMS.md            # Desktop, Android, iOS & WebAssembly build guide
├── src/
│   ├── ComicISO.Demo/          # Bundled sample comic shared by Editor and Reader
│   ├── ComicISO.Format/        # .ciso ZIP container & XML reader/writer
│   ├── ComicISO.Rendering/     # Shared SkiaSharp page & dynamic text renderer
│   ├── ComicISO.Import/        # CBZ, CBR, CB7, CBT, PDF & image importer + bubble cleaner
│   ├── ComicISO.AI/            # Local ONNX Runtime + built-in heuristic bubble detection, OCR & inpainting
│   ├── ComicISO.Editor/        # Avalonia Desktop Editor (Windows, macOS, Linux)
│   ├── ComicISO.Reader.Core/   # Shared Avalonia UI Reader (Desktop, Mobile & Web)
│   ├── ComicISO.Reader.Desktop/# Avalonia Desktop Reader host (Windows, macOS, Linux)
│   ├── ComicISO.Reader.Android/# Avalonia Android Reader host
│   ├── ComicISO.Reader.iOS/    # Avalonia iOS Reader host
│   └── ComicISO.Reader.Browser/# Avalonia WebAssembly Reader host
└── tests/
    └── ComicISO.Tests/         # Unit tests for format, rendering, import, PDF & AI
```

## Documentation

The Editor includes 12 comic fonts. **Bad Comic** and **Balsamiq Sans** are available under **Language → Languages & Fonts Manager...** alongside the existing fonts, for global or per-language presets. Both ship under SIL OFL 1.1; their full copyright and license notices accompany the app and travel inside `fonts/licenses/` in `.ciso` files, including after reopening and saving.

- **Format Specification**: [docs/FORMAT_SPEC.md](docs/FORMAT_SPEC.md)
- **Mobile & Web Build Guide**: [docs/PLATFORMS.md](docs/PLATFORMS.md)

## Getting Started

### Prerequisites
- [.NET 10 SDK](https://dotnet.microsoft.com/download)

### Build, Test & Run
```bash
dotnet build
dotnet test

# Launch the Desktop Reader (Win / macOS / Linux)
dotnet run --project src/ComicISO.Reader.Desktop

# Launch the Desktop Editor (Win / macOS / Linux)
dotnet run --project src/ComicISO.Editor
```
Both applications include **Il segreto di Isla de la Muerte**, the 12-image Italian sample comic in [`demo/`](demo/README.md). The images are embedded in the application, ordered numerically from `1.jpg` to `12.jpg`, and kept in their original JPEG format.

- **Editor**: When no file or pending session is being opened, the sample comic loads automatically. Use **File → Open Demo** to reload a fresh copy. Choose a dialogue page and use Magic Wand to trace a contour and transcribe its original text. The transcription remains editable without changing the original lettering. Click another language tag to prepare and preview its translation; use **File → Save .ciso...** to export your work.
- **Reader**: The sample comic loads on launch and from **Demo**. Its Italian lettering is part of the images. The **Altre opzioni → Demo multilingua** menu item opens the original 2-page example in **Italiano, English, and Español** for live language switching, font scaling, and region outlines.

In the Editor, **drag a page card in the left Pages panel** to change its reading order. A line marks the insertion point; hold the pointer near the top or bottom of the panel to scroll while dragging. The page numbers update automatically, while artwork, contours and translations stay attached to their page. Save the `.ciso` to retain the new order.

The saved archive contains the original image bytes, contour geometry, sampled fill colors, transcriptions and translations. It never contains an image flattened with the translated text. Editor previews and Reader pages are composed on the fly in memory: original language shows the original artwork; a translated balloon gets a fill and the prepared text only while that language is displayed. Missing translations leave the original lettering visible. Existing clean-artwork comics remain supported.

## Contributing

Contributions are very welcome! Whether you want to help with the format specification, SkiaSharp text layout, Avalonia UI, ONNX AI pipelines, or translations, please read [CONTRIBUTING.md](CONTRIBUTING.md) and open an issue or pull request.

## License

The Editor and Reader applications are licensed under **GNU GPL v3.0** — see [LICENSE](LICENSE).

The [native SDK](sdk/README.md), [ComicISO.Format](src/ComicISO.Format/LICENSE), [ComicISO.Rendering](src/ComicISO.Rendering/LICENSE), and [format documentation](docs/LICENSE) are **MIT licensed** and may be used in commercial and closed-source readers. Third-party components and embedded fonts retain their own licenses. Reading/writing this open format in an independent implementation does not require adopting the application's GPL license.


## Building desktop release packages

After the normal tests, use `python scripts/desktop_release.py --rid win-x64 --version 1.1.0` on the target operating system. Other supported RIDs are `linux-x64`, `osx-x64` and `osx-arm64`. The script publishes NativeAOT Editor/Reader executables with embedded native dependencies, exercises each published executable with `--smoke-test`, bundles licenses and creates archives with SHA256 checksums. GitHub Actions performs the four native builds and publishes the release on a `v*` tag.
