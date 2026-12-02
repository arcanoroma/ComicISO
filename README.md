# ComicISO (`.ciso`)

An open, multilingual comic book container format and cross-platform **.NET 10** ecosystem (**Editor** + **Reader**) that separates artwork from localized dynamic text.

Instead of keeping separate `.cbr`/`.cbz` archives for every language, a single `.ciso` file stores:
- **Clean comic pages** (with speech bubble dialogues removed)
- **Layout & bubble geometry** (`layout.xml`) in resolution-independent page coordinates
- **Localized text layers** (`locales/*.xml`) for any number of languages
- **Embedded fonts** (`fonts/*.ttf`, `.otf`, `.woff2`) for accurate typography

## Why ComicISO?

- **One file for all languages**: Add a new translation by dropping in a tiny XML file—no re-exporting hundreds of megabytes of images.
- **Crisp vector text at any zoom**: Text is rendered dynamically on every screen size, from smartphones to 4K displays.
- **Better accessibility**: Enables font scaling, dyslexia-friendly font overrides, and future guided panel/TTS reading.
- **Built for translators & creators**: Separate artwork cleaning from translation so translators never have to touch image editors.

## Planned Architecture

Built with **.NET 10**, **Avalonia UI**, and **SkiaSharp**:

```text
ComicISO/
├── docs/
│   └── FORMAT_SPEC.md          # Full .ciso v1.0 format specification
├── src/
│   ├── ComicISO.Format/        # .ciso ZIP container & XML reader/writer (implemented)
│   ├── ComicISO.Rendering/     # Shared SkiaSharp page & dynamic text renderer (implemented)
│   ├── ComicISO.Reader.Core/   # Shared Avalonia UI Reader for Desktop, Mobile & Web (implemented)
│   ├── ComicISO.Reader.Desktop/# Avalonia Desktop Reader host for Win / macOS / Linux (implemented)
│   ├── ComicISO.Import/        # Importers for CBZ, CBR, CB7, CBT & images + bubble cleaner (implemented)
│   ├── ComicISO.Editor/        # Avalonia Desktop Editor for Windows, macOS, Linux (implemented)
│   └── ComicISO.AI/            # Local ONNX pipelines for detection, inpainting, OCR (planned)
└── tests/
    └── ComicISO.Tests/         # Unit tests for format & rendering
```

## Format Specification

See [docs/FORMAT_SPEC.md](docs/FORMAT_SPEC.md) for the complete `.ciso` v1.0 specification (container layout, ZIP compression strategy, `manifest.xml`, `layout.xml`, and `locales/*.xml`).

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
The Reader launches with a built-in 2-page demo comic in **Italiano, English, and Español** so you can try live language switching, font scaling, and region outlines immediately.

## Contributing

Contributions are very welcome! Whether you want to help with the format specification, SkiaSharp text layout, Avalonia UI, ONNX AI pipelines, or translations, please read [CONTRIBUTING.md](CONTRIBUTING.md) and open an issue or pull request.

## License

This project is licensed under the **GNU General Public License v3.0** — see the [LICENSE](LICENSE) file for details.
