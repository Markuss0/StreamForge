"""Read-only PE and embedded-engine verification; never executes the application.

Runtime behavior is recorded separately in runtime-validation.json. This check
does not infer runtime success or a device-policy failure from PE integrity.
"""
import argparse
import hashlib
import io
import json
import pathlib
import re
import struct
import urllib.parse
import zipfile

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument('executable', type=pathlib.Path)
parser.add_argument('--runtime-validation', type=pathlib.Path,
                    default=pathlib.Path(__file__).with_name('runtime-validation.json'))
args = parser.parse_args()
exe = args.executable
data = exe.read_bytes()
u16 = lambda offset: struct.unpack_from('<H', data, offset)[0]
u32 = lambda offset: struct.unpack_from('<I', data, offset)[0]
assert data[:2] == b'MZ'
pe = u32(0x3c)
assert data[pe:pe+4] == b'PE\x00\x00'
section_count = u16(pe+6)
optional = pe+24
magic = u16(optional)
assert magic in (0x10b, 0x20b)
directories = optional + (96 if magic == 0x10b else 112)
section_table = optional + u16(pe+20)
sections = []
for index in range(section_count):
    offset = section_table + index*40
    name = data[offset:offset+8].rstrip(b'\x00').decode('ascii')
    virtual_size, virtual_address, raw_size, raw_offset = struct.unpack_from('<IIII', data, offset+8)
    sections.append((name, virtual_address, max(virtual_size, raw_size), raw_offset))


def address(rva):
    for _, virtual_address, size, raw_offset in sections:
        if virtual_address <= rva < virtual_address + size:
            return raw_offset + rva - virtual_address
    raise AssertionError(f'Invalid virtual address {rva}')


cli_rva, cli_size = struct.unpack_from('<II', data, directories+14*8)
assert cli_size >= 72
cli = address(cli_rva)
metadata_rva, metadata_size = struct.unpack_from('<II', data, cli+8)
assert data[address(metadata_rva):address(metadata_rva)+4] == b'BSJB'
flags, entrypoint = struct.unpack_from('<II', data, cli+16)
assert entrypoint != 0 and flags & 1
resource_rva, resource_size = struct.unpack_from('<II', data, cli+24)
resource_start = address(resource_rva)
resources = []
cursor = 0
while cursor < resource_size:
    length = u32(resource_start+cursor)
    assert 0 < length <= resource_size - cursor - 4
    resources.append(data[resource_start+cursor+4:resource_start+cursor+4+length])
    cursor = (cursor+4+length+7) & ~7
archive_bytes = next((item for item in resources if item[:4] == b'PK\x03\x04'), None)
json_resources = []
for item in resources:
    try:
        candidate = json.loads(item.decode('utf-8-sig'))
        if isinstance(candidate, dict) and 'bundleId' in candidate:
            json_resources.append(candidate)
    except (UnicodeDecodeError, json.JSONDecodeError):
        pass
assert len(json_resources) == 1, 'Expected one dependency manifest'
manifest = json_resources[0]
if archive_bytes is not None:
    with zipfile.ZipFile(io.BytesIO(archive_bytes)) as archive:
        assert archive.testzip() is None
        archive_paths = archive.namelist()
        manifest_paths = [item['path'].replace('\\', '/') for item in manifest['files']]
        assert len(archive_paths) == len(set(archive_paths)), 'Duplicate ZIP entries'
        assert len(manifest_paths) == len(set(manifest_paths)), 'Duplicate manifest entries'
        assert set(archive_paths) == set(manifest_paths), 'ZIP and manifest file lists differ'
        for item in manifest['files']:
            content = archive.read(item['path'].replace('\\', '/'))
            assert hashlib.sha256(content).hexdigest().lower() == item['sha256'].lower(), item['path']
        for name in ('yt-dlp.exe','ffmpeg.exe','ffprobe.exe','deno.exe'):
            assert name in archive_paths
    package_mode = 'offline-engine'
    verified_embedded_files = len(manifest['files'])
    crc_result = 'passed'
else:
    assert len(data) < 5 * 1024 * 1024, 'Public bootstrap EXE unexpectedly large'
    assert len(manifest['assets']) == 3
    runtime_paths = []
    for asset in manifest['assets']:
        parsed = urllib.parse.urlsplit(asset['url'])
        assert parsed.scheme == 'https' and parsed.hostname in {'github.com', 'www.gyan.dev', 'gyan.dev'}
        assert parsed.username is None and parsed.password is None and parsed.port in (None, 443)
        assert re.fullmatch(r'[0-9a-f]{64}', asset['sha256'])
        assert asset['kind'] in {'exe', 'zip'}
        for item in asset['files']:
            assert re.fullmatch(r'[0-9a-f]{64}', item['sha256'])
            assert '/' not in item['path'] and '\\' not in item['path']
            archive_path = pathlib.PurePosixPath(item['archivePath'])
            assert not archive_path.is_absolute() and '..' not in archive_path.parts
            runtime_paths.append(item['path'])
    assert len(runtime_paths) == 4 and set(runtime_paths) == {'yt-dlp.exe','ffmpeg.exe','ffprobe.exe','deno.exe'}
    package_mode = 'online-bootstrap'
    verified_embedded_files = 0
    crc_result = 'not applicable (no engine archive)'
report = {
    'file': exe.name,
    'size': len(data),
    'sha256': hashlib.sha256(data).hexdigest(),
    'format': 'Windows managed PE executable, AnyCPU, WinForms',
    'entry_point_present': True,
    'embedded_resources': len(resources),
    'bundle_id': manifest['bundleId'],
    'package_mode': package_mode,
    'verified_embedded_files': verified_embedded_files,
    'zip_crc': crc_result,
    'third_party_binaries_embedded': archive_bytes is not None,
    'unsigned': u32(directories+4*8+4) == 0,
    'check_scope': 'Read-only PE structure, entry point and dependency-resource verification; no application or external tool was executed.',
    'execution': 'Not assessed by this integrity check. See runtime-validation.json for actual runtime checks and their limits.',
    'runtime_validation': {
        'report': 'runtime-validation.json',
        'available': args.runtime_validation.is_file()
    }
}
if args.runtime_validation.is_file():
    report['runtime_validation']['sha256'] = hashlib.sha256(args.runtime_validation.read_bytes()).hexdigest()
print(json.dumps(report, indent=2, ensure_ascii=False))
