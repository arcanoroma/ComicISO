# ComicISO Native Reader SDK 1.0.0 — Windows x64

Read-only C/C++ SDK for `.ciso` 1.0. MIT licensed, including the shared Format and Rendering components. Commercial and closed-source integration is permitted with the license notices. Editor and Reader applications remain GPL-3.0.

The public DLL is written in C++ with a stable C ABI. It forwards rendering to `comiciso_engine.dll`, the **same C# Format/Rendering implementation compiled to native machine code with .NET Native AOT**. This is not a separate pure-C++ rendering implementation. A .NET runtime installation is **not required**. The build toolchain requires .NET 10 and MSVC. The engine includes native runtime support and Skia; no Avalonia, Editor, OCR, translation providers or archive-writing API is included.

## Distribute these files together

- `comiciso.dll` — four public C functions
- `comiciso_engine.dll` — self-contained native read/render engine
- `libSkiaSharp.dll` — native image and text rendering
- `LICENSE` and `licenses/` — all accompanying copyright/license notices

For compilation, add `comiciso.h` to the include path and link `comiciso.lib`. Use x64 applications; this release does not provide x86/ARM binaries. Keep the three DLLs beside the executable or use your application's safe DLL search configuration. Do not mix versions. Windows 10/11 x64 is the supported target.

## Four functions

| Function | Purpose |
|---|---|
| `ciso_open(path_utf8, &handle, &error)` | Open an archive read-only. Returns an opaque handle; sets it to zero on failure. |
| `ciso_read(handle, buffer, capacity, &required, &error)` | Read UTF-8 JSON with title, format version, page count, pages in reading order, languages and reading direction. |
| `ciso_render(handle, page_number, language_utf8, width, height, buffer, capacity, &required, &error)` | Render a complete BMP into caller-owned memory. |
| `ciso_close(handle, &error)` | Release the archive and file handle. |

All return `ciso_status` (`int32_t`), use `__cdecl` and never throw across the ABI. All strings are NUL-terminated UTF-8, including paths. `ciso_error*` is optional, caller-owned, and contains a 512-byte diagnostic cleared on every call. Always inspect the status, not the diagnostic text.

For `read` and `render`, first pass `nullptr, 0` to obtain `required`: `CISO_BUFFER_TOO_SMALL` is the expected response. Allocate that many bytes and call again. A too-small buffer is not modified. `required` is mandatory and includes the trailing NUL for JSON, but there is no NUL after a BMP. The caller owns all buffers, can cache or free them at any time, and can keep them after closing the archive. There is no cross-runtime memory allocation/free API.

### Render contract

- Page numbers are **1-based manifest order**, independent of filenames/IDs and `ltr`/`rtl`.
- Language uses the exact declared BCP-47 code, matched case-insensitively. NULL/empty selects `defaultLanguage`. Undeclared languages return `CISO_LANGUAGE_NOT_FOUND`; there is no network translation.
- Resolution is in **pixels**, not DPI. Width and height >0 give the exact BMP dimensions, preserving aspect ratio with white letterboxing. One zero derives that dimension from logical aspect ratio (nearest integer, ties to even). Both zero use the manifest dimensions. Bounds: 1–16384 per side and at most 100 million output pixels.
- Output is a standard complete BMP file: 14-byte BITMAPFILEHEADER + 40-byte BITMAPINFOHEADER, `BM`, BI_RGB, 24-bit BGR, positive height/bottom-up, rows padded to a multiple of four bytes. Transparent artwork is composited on white. Consumers may decode it, save it, upload it to a texture, or use the DIB beginning at byte 14 with pixels at byte 54. The API does not return a Windows `HBITMAP`.
- Original-language regions preserve archived lettering; translated regions get the stored background fill and prepared text in memory. Missing/empty translations leave original artwork visible. Legacy clean-artwork comics remain supported.
- Rendering uses bundled fonts from the archive and system fallbacks. Supported image codecs and typography match the current shared renderer; pixel-identical fallback typography across computers is not guaranteed. The format's optional features are not all implemented (see the specification).
- The DLL never writes to the archive, generates translations, extracts files to disk, or saves BMPs.

### Metadata JSON

```json
{"apiVersion":1,"formatVersion":"1.0","title":"Example","defaultLanguage":"it","readingDirection":"ltr","pageCount":1,"pages":[{"number":1,"id":"p001","width":1600,"height":2400,"spread":false}],"languages":[{"code":"it","name":"Italiano"}]}
```

### Status values

| Value | Meaning |
|---|---|
| 0 | Success |
| 1 | Buffer too small / size query |
| -1 | Invalid argument or resolution |
| -2 | Unknown/closed handle |
| -3 | Invalid/unsupported archive |
| -4 | File/access error |
| -5 | Page outside 1..pageCount |
| -6 | Language absent from manifest |
| -7 | Image/render failure |
| -8 | Other internal error |

## C++ example

See [`examples/render.cpp`](examples/render.cpp) for complete error handling and RAII closing. The essential call is:

```cpp
uint64_t required = 0;
auto status = ciso_render(comic, 1, "en", 1600, 0, nullptr, 0, &required, &error);
if (status == CISO_BUFFER_TOO_SMALL) {
    std::vector<uint8_t> bmp(required);
    status = ciso_render(comic, 1, "en", 1600, 0, bmp.data(), bmp.size(), &required, &error);
    // On CISO_OK, bmp contains the complete BMP; use it however your reader needs.
}
```

Each handle serializes its operations; different handles can be used concurrently. A concurrent close waits for an in-progress operation; later operations fail with invalid handle. Close every successful open. As with all C APIs, pointers must address valid memory for the declared capacity. **Keep the SDK loaded for the process lifetime**: unloading a Native AOT engine with `FreeLibrary` is unsupported. Closing comic handles is supported and required.

## Build and test

Install the .NET 10 SDK and Visual Studio/Build Tools with **Desktop development with C++** (MSVC x64 + Windows SDK). In PowerShell from the repository root:

```powershell
./sdk/build.ps1
python ./sdk/tests/test_native.py ./sdk/dist/win-x64/comiciso.dll
./sdk/dist/win-x64/render.exe example.ciso page.bmp en
./sdk/package.ps1
```

The Python test uses only the standard library, calls the real C++ DLL, and creates its own synthetic fixtures. Its bundled Balsamiq Sans test font includes its SIL OFL notice; it is not a mandatory application font. Build output is ignored by git. `package.ps1` produces a redistributable ZIP and SHA256; the workflow publishes them as release assets for `sdk-v*` tags. It includes the full SDK source and matching MIT Format/Rendering sources so the package can be rebuilt.

## SDK resource limits

For predictable resource use, this implementation rejects duplicate/unsafe ZIP paths, more than 65536 entries, an entry over 256 MiB, XML over 16 MiB, or aggregate expanded size over 8 GiB. Logical page dimensions must be positive, page IDs and language codes unique, defaultLanguage declared, and the format version 1.0. These are SDK implementation limits, not new requirements on every independent `.ciso` reader. The library processes local untrusted files; host applications should apply their usual process isolation/resource policies when appropriate.

The public format specification is [`docs/FORMAT_SPEC.md`](../docs/FORMAT_SPEC.md). Implementing your own reader does not require using this SDK.
