# Contributing to ComicISO

Thank you for your interest in contributing to **ComicISO**!

## Ways to Contribute
- **Format Specification**: Suggest improvements or edge cases in `docs/FORMAT_SPEC.md`.
- **Core Libraries**: Help build `ComicISO.Format`, `ComicISO.Rendering` (SkiaSharp), `ComicISO.Import`, and `ComicISO.AI` (ONNX).
- **Applications**: Contribute to the Avalonia UI **Editor** (Windows/macOS/Linux) and **Reader** (Desktop/Mobile/Web).
- **Testing & Bug Reports**: Open an issue with clear reproduction steps.

## Development Setup
1. Install the [.NET 10 SDK](https://dotnet.microsoft.com/download).
2. Fork and clone the repository.
3. Run `dotnet build` and `dotnet test` to verify your setup.
4. Create a feature branch (`git checkout -b feat/your-feature`), commit your changes, and open a Pull Request.

## Code Style
- Follow standard C# / .NET conventions (`nullable` enabled, clear XML doc comments on public APIs).
- Keep unit tests passing and add tests for new format or rendering features.

## License
By contributing, you agree that your contributions will be licensed under the **GNU General Public License v3.0**.
