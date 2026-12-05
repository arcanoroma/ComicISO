"""Two-pass NativeAOT publishing with native dependencies embedded in the final executable."""
import hashlib
import json
import os
from pathlib import Path
import shutil
import struct
import subprocess
import tempfile
import xml.etree.ElementTree as ET

def run(*args, **kwargs):
    print('+', ' '.join(map(str, args)), flush=True)
    subprocess.run(list(map(str, args)), check=True, **kwargs)

def verify_native(path, rid):
    with path.open('rb') as binary:
        header = binary.read(4096)
    if rid.startswith('win'):
        pe = struct.unpack_from('<I', header, 0x3c)[0]
        if header[:2] != b'MZ' or header[pe:pe+4] != b'PE\0\0':
            raise RuntimeError('Expected native PE executable')
        optional = pe + 24
        data_dir = optional + (112 if struct.unpack_from('<H', header, optional)[0] == 0x20b else 96)
        if struct.unpack_from('<II', header, data_dir + 14 * 8) != (0, 0):
            raise RuntimeError('Executable still contains a managed CLR header')
    elif rid.startswith('linux') and header[:4] != b'\x7fELF':
        raise RuntimeError('Expected native ELF executable')
    elif rid.startswith('osx') and header[:4] not in [b'\xcf\xfa\xed\xfe', b'\xfe\xed\xfa\xcf']:
        raise RuntimeError('Expected native Mach-O executable')

def publish(root, project, rid, version, destination):
    name = project.stem
    native_name = name + ('.exe' if rid.startswith('win') else '')
    build = destination.parent / (destination.name + '-native-build')
    raw, bundled = build / 'raw', build / 'bundled'
    if build.exists() or destination.exists():
        raise RuntimeError(f'Native build output already exists: {build}')
    raw.mkdir(parents=True)
    common = ['dotnet', 'publish', str(project), '-c', 'Release', '-r', rid,
              '-p:PublishAot=true', '-p:PublishTrimmed=true', '-p:TrimmerSingleWarn=false',
              '-p:PublishSingleFile=false', '-p:NuGetAudit=false', '-p:DebugType=None',
              '-p:DebugSymbols=false', f'-p:Version={version}']
    run(*common, '-o', raw, cwd=root)
    verify_native(raw / native_name, rid)
    run(raw / native_name, '--smoke-test', cwd=raw, timeout=180)
    forbidden = {'coreclr.dll', 'libcoreclr.so', 'libcoreclr.dylib', 'System.Private.CoreLib.dll', 'hostfxr.dll', 'hostpolicy.dll'}
    files = []
    for path in sorted(raw.rglob('*')):
        if not path.is_file() or path.name == native_name or path.suffix.lower() in ['.pdb', '.lib', '.exp']:
            continue
        relative = path.relative_to(raw).as_posix()
        if path.name in forbidden:
            raise RuntimeError(f'A managed runtime leaked into the AOT output: {relative}')
        if rid.startswith('win') and ('x86' in path.relative_to(raw).parts or 'arm64' in path.relative_to(raw).parts):
            continue
        if not rid.startswith('win') and path.suffix.lower() == '.dll':
            continue
        files.append({'path': relative, 'sha256': hashlib.sha256(path.read_bytes()).hexdigest()})
    # Include the distributable notices inside the binary as well as beside it.
    from desktop_release import copy_notices
    notices = build / 'notices'; notices.mkdir()
    copy_notices(notices, project)
    resources = [(raw / item['path'], item['path']) for item in files]
    for path in sorted((notices / 'licenses').rglob('*')):
        if path.is_file():
            relative = 'licenses/' + path.relative_to(notices / 'licenses').as_posix()
            if not any(item['path'] == relative for item in files):
                files.append({'path': relative, 'sha256': hashlib.sha256(path.read_bytes()).hexdigest()})
                resources.append((path, relative))
    manifest = {'id': hashlib.sha256(json.dumps(files, sort_keys=True).encode()).hexdigest(), 'files': files}
    manifest_path = build / 'manifest.json'
    manifest_path.write_text(json.dumps(manifest), encoding='utf-8')
    props = ET.Element('Project'); group = ET.SubElement(props, 'ItemGroup')
    for source, relative in resources:
        ET.SubElement(group, 'EmbeddedResource', Include=str(source), LogicalName='ComicISO.NativeBundle/' + relative)
    ET.SubElement(group, 'EmbeddedResource', Include=str(manifest_path), LogicalName='ComicISO.NativeBundle.manifest.json')
    props_path = build / 'NativeBundle.props'
    ET.ElementTree(props).write(props_path, encoding='utf-8', xml_declaration=True)
    run(*common, f'-p:NativeBundleProps={props_path}', '-o', bundled, cwd=root)
    verify_native(bundled / native_name, rid)
    destination.mkdir(parents=True)
    shutil.copy2(bundled / native_name, destination / native_name)
    shutil.copytree(notices / 'licenses', destination / 'licenses')
    # Run with only the executable in a clean directory and a fresh dependency cache.
    with tempfile.TemporaryDirectory(prefix='comiciso-aot-') as temporary:
        isolated = Path(temporary)
        shutil.copy2(destination / native_name, isolated / native_name)
        env = os.environ.copy(); env['COMICISO_NATIVE_CACHE'] = str(isolated / 'cache')
        run(isolated / native_name, '--smoke-test', cwd=isolated, env=env, timeout=180)
        if not (isolated / 'cache').is_dir():
            raise RuntimeError('The standalone executable did not extract its embedded dependency bundle')
    print(f'NativeAOT standalone check passed: {destination / native_name}', flush=True)
    return destination / native_name
