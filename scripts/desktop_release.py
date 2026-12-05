"""Build and verify self-contained desktop packages (Python standard library only)."""
import argparse
import hashlib
import json
from pathlib import Path
import plistlib
import re
import shutil
import subprocess
import tarfile
import xml.etree.ElementTree as ET
import zipfile

ROOT = Path(__file__).resolve().parents[1]

def run(*args, **kwargs):
    print('+', ' '.join(map(str, args)), flush=True)
    subprocess.run(list(map(str, args)), check=True, **kwargs)

def copy_notices(destination, project):
    notices = destination / 'licenses'
    notices.mkdir(parents=True, exist_ok=True)
    for relative, name in [('LICENSE', 'ComicISO-GPL-3.0.txt'), ('src/ComicISO.Format/LICENSE', 'ComicISO.Format-MIT.txt'), ('src/ComicISO.Rendering/LICENSE', 'ComicISO.Rendering-MIT.txt'), ('sdk/licenses/dotnet-LICENSE.txt', 'dotnet-MIT.txt'), ('src/ComicISO.AI/tessdata/LICENSE', 'tessdata-Apache-2.0.txt')]:
        shutil.copy2(ROOT / relative, notices / name)
    for folder in ['src/ComicISO.UI/Assets', 'src/ComicISO.Editor/Assets/Fonts']:
        for path in (ROOT / folder).rglob('*.txt'):
            shutil.copy2(path, notices / path.name)
    assets = json.loads((project.parent / 'obj/project.assets.json').read_text(encoding='utf-8-sig'))
    package_roots = [Path(p) for p in assets['packageFolders']]
    packages = []
    for key, info in sorted(assets['libraries'].items()):
        if info.get('type') != 'package':
            continue
        base = next((p / info['path'] for p in package_roots if (p / info['path']).is_dir()), None)
        if base is None:
            raise RuntimeError(f'Missing dependency notices source: {key}')
        record = {'package': key}
        nuspec = next(base.glob('*.nuspec'), None)
        if nuspec:
            metadata = ET.parse(nuspec).getroot().find('{*}metadata')
            if metadata is not None:
                for field in ['authors', 'copyright', 'license', 'projectUrl']:
                    node = metadata.find('{*}' + field)
                    if node is not None:
                        record[field] = node.text
                node = metadata.find('{*}license')
                if node is not None and node.get('type') == 'file' and node.text:
                    license_file = base / node.text
                    if license_file.is_file():
                        shutil.copy2(license_file, notices / (key.replace('/', '-') + '-' + license_file.name))
        packages.append(record)
        for notice in base.rglob('*'):
            if notice.is_file() and re.match(r'^(license|licence|notice|copying|third.?party.?notices)(\.|$)', notice.name, re.I):
                suffix = str(notice.relative_to(base)).replace('/', '-').replace('\\', '-')
                shutil.copy2(notice, notices / (key.replace('/', '-') + '-' + suffix))
    (notices / 'third-party-packages.json').write_text(json.dumps(packages, indent=2, ensure_ascii=False), encoding='utf-8')

def build(rid, version, output):
    if rid not in ['win-x64', 'linux-x64', 'osx-x64', 'osx-arm64']:
        raise ValueError('Unsupported desktop target')
    if not re.fullmatch(r'\d+\.\d+\.\d+(?:-[A-Za-z0-9.-]+)?', version):
        raise ValueError('Invalid release version')
    output.mkdir(parents=True, exist_ok=True)
    for app, project_name in [('Editor', 'ComicISO.Editor'), ('Reader', 'ComicISO.Reader.Desktop')]:
        package_name = f'ComicISO-{app}-{version}-{rid}'
        staging = output / 'staging' / package_name
        if staging.exists():
            raise RuntimeError(f'Output already exists: {staging}')
        project = ROOT / f'src/{project_name}/{project_name}.csproj'
        from native_bundle import publish
        exe = publish(ROOT, project, rid, version, staging)
        readme = f'''ComicISO {app} {version} — {rid}

NativeAOT build: the application is compiled into one native executable. No .NET installation is needed.
Native dependencies are embedded and extracted into a versioned per-user cache at startup.
'''
        if rid.startswith('win'):
            readme += f'Run {project_name}.exe from the extracted folder. The executable can be used on its own; its dependencies and notices are embedded.\n'
        elif rid.startswith('osx'):
            readme += f'Open ComicISO {app}.app. The bundle is ad-hoc signed and is not notarized with an Apple Developer identity.\n'
        else:
            readme += f'Run ./{project_name} from an X11 or Wayland desktop with the normal Avalonia system dependencies (including fontconfig).\n'
        readme += '''
Reader formats: CISO, CBZ, CBR and PDF.
Drag anywhere on the top title bar to move the window.
Original artwork is preserved; translated lettering is composed in memory.
Ctrl + wheel zooms the comic. Wheel page turns have resistance, then hold at
the top/bottom until a 250 ms pause ends the gesture.
Editor OCR, contour tracing and translation use only a waiting cursor.

Editor/Reader: GPL-3.0. Shared Format/Rendering and native SDK: MIT.
Fonts and other dependencies retain their accompanying licenses.
Source and releases: https://github.com/arcanoroma/ComicISO
'''
        (staging / 'README.txt').write_text(readme, encoding='utf-8')
        if rid.startswith('osx'):
            app_bundle = staging.parent / (package_name + '-bundle') / f'ComicISO {app}.app'
            macos = app_bundle / 'Contents/MacOS'
            resources = app_bundle / 'Contents/Resources'
            resources.mkdir(parents=True)
            shutil.move(str(staging), str(macos))
            shutil.copytree(macos / 'licenses', resources / 'licenses')
            plist = {'CFBundleName': f'ComicISO {app}', 'CFBundleDisplayName': f'ComicISO {app}',
                     'CFBundleIdentifier': f'org.comiciso.{app.lower()}', 'CFBundleVersion': version.split('-')[0],
                     'CFBundleShortVersionString': version.split('-')[0], 'CFBundleExecutable': project_name,
                     'CFBundlePackageType': 'APPL', 'NSHighResolutionCapable': True, 'LSMinimumSystemVersion': '15.0',
                     'NSPrincipalClass': 'NSApplication', 'LSApplicationCategoryType': 'public.app-category.graphics-design' if app == 'Editor' else 'public.app-category.books'}
            (app_bundle / 'Contents/Info.plist').write_bytes(plistlib.dumps(plist))
            (app_bundle / 'Contents/PkgInfo').write_bytes(b'APPL????')
            run('codesign', '--force', '--deep', '--sign', '-', app_bundle)
            run('codesign', '--verify', '--deep', '--strict', app_bundle)
            run(macos / project_name, '--smoke-test', cwd=macos, timeout=120)
            archive = output / (package_name + '.zip')
            run('ditto', '-c', '-k', '--sequesterRsrc', '--keepParent', app_bundle, archive)
        elif rid.startswith('linux'):
            exe.chmod(exe.stat().st_mode | 0o111)
            archive = output / (package_name + '.tar.gz')
            with tarfile.open(archive, 'w:gz') as tar:
                tar.add(staging, arcname=package_name)
        else:
            archive = output / (package_name + '.exe')
            shutil.copy2(exe, archive)
        with archive.open('rb') as binary:
            digest = hashlib.file_digest(binary, 'sha256').hexdigest()
        archive.with_name(archive.name + '.sha256').write_text(f'{digest}  {archive.name}\n', encoding='ascii')
        print(f'Packaged {archive.name}: {archive.stat().st_size} bytes, SHA256 {digest}', flush=True)

if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--rid', required=True)
    parser.add_argument('--version', required=True)
    parser.add_argument('--output', type=Path, default=ROOT / 'dist/desktop')
    args = parser.parse_args()
    build(args.rid, args.version, args.output.resolve())
