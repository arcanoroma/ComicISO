ComicISO Native Reader SDK for Windows x64, licensed under MIT for open-source and proprietary integration.

- Four public C functions in a C++ DLL: open, metadata read, in-memory BMP render, close.
- Render by 1-based manifest page number, declared language and pixel resolution.
- Caller-owned 24-bit BMP buffers; no temporary files or archive modification.
- Original artwork and on-the-fly translations use the shared renderer compiled with Native AOT. No .NET runtime installation required.
- Includes C/C++ header, import library, runnable C++ example, source, build scripts, native ABI tests and third-party notices.
- Ship comiciso.dll, comiciso_engine.dll and libSkiaSharp.dll together. Keep the engine loaded for process lifetime.

See sdk/README.md for the ABI contract, platform requirements, resource limits and optional format features. Editor and Reader applications remain GPL-3.0; the SDK, Format, Rendering and format documentation are MIT.
