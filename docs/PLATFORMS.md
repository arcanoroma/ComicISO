# ComicISO Reader — Cross-Platform Build & Run Guide

ComicISO shares all Reader UI and `.ciso` rendering logic inside `src/ComicISO.Reader.Core` (Avalonia 12.2.1 + SkiaSharp). Each platform has a thin host project:

| Target | Project | Lifetime | Included in `ComicISO.slnx` |
| --- | --- | --- | --- |
| Desktop (Windows / macOS / Linux) | `src/ComicISO.Reader.Desktop` | `IClassicDesktopStyleApplicationLifetime` | Yes |
| WebAssembly (Browser) | `src/ComicISO.Reader.Browser` | `ISingleViewApplicationLifetime` | No (requires `wasm-tools` workload) |
| Android | `src/ComicISO.Reader.Android` | `ISingleViewApplicationLifetime` | No (requires `android` workload) |
| iOS | `src/ComicISO.Reader.iOS` | `ISingleViewApplicationLifetime` | No (requires `ios` workload on macOS) |

> **Why are Browser, Android, and iOS not in `ComicISO.slnx`?**
> Keeping workload-dependent platform heads outside the default solution ensures `dotnet build` and `dotnet test` succeed out of the box on any machine (and in CI) with only the standard .NET 10 SDK installed.

---

## Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- Check installed workloads at any time with:
  ```bash
  dotnet workload list
  ```

---

## 1. Desktop (Windows, macOS, Linux)

No additional workloads are required.

```bash
# Build & test the full solution
dotnet build
dotnet test

# Run the Desktop Reader
dotnet run --project src/ComicISO.Reader.Desktop

# Optionally pass a .ciso file directly
dotnet run --project src/ComicISO.Reader.Desktop -- path/to/comic.ciso
```

---

## 2. WebAssembly (Browser)

### Install Workload
```bash
dotnet workload install wasm-tools
```

### Build & Run
```bash
dotnet build src/ComicISO.Reader.Browser/ComicISO.Reader.Browser.csproj
dotnet run --project src/ComicISO.Reader.Browser/ComicISO.Reader.Browser.csproj
```

Open the local URL printed by the dev server in any modern WebAssembly-capable browser.

### Publish Static Site
```bash
dotnet publish src/ComicISO.Reader.Browser/ComicISO.Reader.Browser.csproj -c Release
```

The static output is generated under `src/ComicISO.Reader.Browser/bin/Release/net10.0-browser/publish/wwwroot/`.

---

## 3. Android

### Prerequisites
- Android SDK (API 21+ supported; latest stable compile SDK recommended)
- OpenJDK 17+
- An Android emulator or a USB-connected device with USB debugging enabled

### Install Workload
```bash
dotnet workload install android
```

### Build & Deploy
```bash
# Build APK
dotnet build src/ComicISO.Reader.Android/ComicISO.Reader.Android.csproj -c Release

# Build, install, and launch on a connected device or running emulator
dotnet build src/ComicISO.Reader.Android/ComicISO.Reader.Android.csproj -t:Run
```

---

## 4. iOS

### Prerequisites
- macOS with Xcode installed and command-line tools configured (`xcode-select --install`)
- iOS Simulator runtime (or an Apple Developer signing identity for physical devices)

### Install Workload
```bash
dotnet workload install ios
```

### Build & Run
```bash
# Build for iOS Simulator (Apple Silicon)
dotnet build src/ComicISO.Reader.iOS/ComicISO.Reader.iOS.csproj -r iossimulator-arm64

# Run on an iOS Simulator
dotnet build src/ComicISO.Reader.iOS/ComicISO.Reader.iOS.csproj -t:Run -r iossimulator-arm64
```

For Intel Macs, replace `iossimulator-arm64` with `iossimulator-x64`. For a physical device, target `-r ios-arm64` with a valid provisioning profile.

---

## Continuous Integration

GitHub Actions (`.github/workflows/ci.yml`) runs `dotnet restore`, `dotnet build --no-restore --configuration Release`, and `dotnet test --no-build --configuration Release` across `ubuntu-latest`, `windows-latest`, and `macos-latest` on every push to `main` and every pull request.
