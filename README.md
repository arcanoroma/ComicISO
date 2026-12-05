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

## Native C/C++ SDK and open specification

Anyone can implement a reader using the public [`.ciso` 1.0 specification](docs/FORMAT_SPEC.md), or integrate the [MIT Windows x64 native SDK](sdk/README.md). It exposes four C functions from a C++ DLL: open, metadata read, render to a caller-owned BMP by page/language/resolution, and close. The shared renderer is compiled with Native AOT; a .NET runtime installation is not required. Ship the three runtime DLLs and accompanying notices together.

See [SDK release downloads](https://github.com/arcanoroma/ComicISO/releases), [C/C++ API header](sdk/include/comiciso.h), and [example](sdk/examples/render.cpp). To build locally, use `./sdk/build.ps1`; SDK binaries and complete matching source are packaged with `./sdk/package.ps1`. The format documentation and SDK may be used independently of the GPL applications.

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
The Reader launches with a built-in 2-page demo comic in **Italiano, English, and Español** so you can try live language switching, font scaling, and region outlines immediately.

## Contributing

Contributions are very welcome! Whether you want to help with the format specification, SkiaSharp text layout, Avalonia UI, ONNX AI pipelines, or translations, please read [CONTRIBUTING.md](CONTRIBUTING.md) and open an issue or pull request.

## License

The Editor and Reader applications remain **GPL-3.0** — see [LICENSE](LICENSE). The [native SDK](sdk/README.md), [Format](src/ComicISO.Format/LICENSE), [Rendering](src/ComicISO.Rendering/LICENSE), and [format documentation](docs/LICENSE) are **MIT licensed**, including for commercial and closed-source readers. Third-party components and font/artwork content retain their own licenses.

