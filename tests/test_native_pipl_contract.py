"""Independent contract regression for dual-resource (PIPL/16000 + JSON_PIPL) RECAST.8li."""
import ctypes
import json
import struct
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / 'scripts'))
import pipl_resource


def check(cond: bool, label: str):
    if not cond:
        raise AssertionError('FAIL: ' + label)
    print('PASS:', label)


def verify_pipl_bytes(blob: bytes, component: dict):
    parsed = pipl_resource.parse_windows_pipl(blob)
    check(parsed['prefix'] == 1 and parsed['version'] == 0, 'PIPL header has Windows prefix=1 and version=0')
    by_key = {p['key']: p for p in parsed['properties']}
    check(by_key['kind']['vendor'] == '8BIM' and struct.unpack('<I', by_key['kind']['data'])[0] == pipl_resource.KIND_ACTIONS, 'kind is 8BIM/8LIZ (Actions)')
    name_raw = by_key['name']['data']
    name_len = name_raw[0]
    check(name_raw[1:1 + name_len].decode('ascii') == component['Name'], 'name Pascal string matches PiPLs.json')
    catg_raw = by_key['catg']['data']
    catg_len = catg_raw[0]
    check(catg_raw[1:1 + catg_len].decode('ascii') == component['Category'], 'catg Pascal string matches PiPLs.json')
    sub_v, maj_v = struct.unpack('<HH', by_key['vers']['data'])
    check(maj_v == component['Version'] and sub_v == component['SubVersion'], 'vers matches Version/SubVersion')
    cmpt_ver = struct.unpack_from('<I', by_key['cmpt']['data'], 0)[0]
    cmpt_name = by_key['cmpt']['data'][4:].split(b'\x00', 1)[0].decode('ascii')
    expected_cmpt_ver = (
        (component['ComponentVersionShortNum'] << 16)
        | (component['ComponentVersionMinorRevNum'] << 8)
        | component['ComponentVersionDotRevNum']
    )
    check(cmpt_ver == expected_cmpt_ver and cmpt_name == component['ComponentName'], 'cmpt version and name match PiPLs.json')
    entry = by_key['8664']['data'].split(b'\x00', 1)[0].decode('ascii')
    check(entry == component['CodeEntryPointWin64'] == 'AutoPluginMain', '8664 Win64 entry point matches AutoPluginMain')
    enbl = by_key['enbl']['data'].split(b'\x00', 1)[0].decode('ascii')
    check(enbl == component['EnableInfo'], 'enbl matches EnableInfo')
    check(struct.unpack('<I', by_key['prst']['data'])[0] == 1, 'prst persistent flag is 1')
    check(by_key['AcpM']['vendor'] == 'ADBE' and struct.unpack('<I', by_key['AcpM']['data'])[0] == 0, 'AcpM flags keep Startup/Shutdown enabled')
    check('hstm' not in by_key, 'hstm omitted when no binary aete dictionary is present')


def verify_binary(plugin_path: Path, pipl_json_bytes: bytes, component: dict):
    raw = plugin_path.read_bytes()
    pe_off = struct.unpack_from('<I', raw, 0x3c)[0]
    machine = struct.unpack_from('<H', raw, pe_off + 4)[0]
    check(raw[pe_off:pe_off + 4] == b'PE\x00\x00' and machine == 0x8664, 'RECAST.8li is a valid x64 PE binary')
    check(b'AutoPluginMain' in raw, 'RECAST.8li exports AutoPluginMain')

    k32 = ctypes.WinDLL('kernel32', use_last_error=True)
    k32.LoadLibraryExW.restype = ctypes.c_void_p
    k32.LoadLibraryExW.argtypes = [ctypes.c_wchar_p, ctypes.c_void_p, ctypes.c_uint32]
    k32.FindResourceW.restype = ctypes.c_void_p
    k32.FindResourceW.argtypes = [ctypes.c_void_p, ctypes.c_void_p, ctypes.c_void_p]
    k32.SizeofResource.restype = ctypes.c_uint32
    k32.SizeofResource.argtypes = [ctypes.c_void_p, ctypes.c_void_p]
    k32.LoadResource.restype = ctypes.c_void_p
    k32.LoadResource.argtypes = [ctypes.c_void_p, ctypes.c_void_p]
    k32.LockResource.restype = ctypes.c_void_p
    k32.LockResource.argtypes = [ctypes.c_void_p]
    k32.FreeLibrary.argtypes = [ctypes.c_void_p]

    mod = k32.LoadLibraryExW(str(plugin_path), None, 0x00000002)
    check(bool(mod), 'RECAST.8li loads cleanly as read-only datafile')
    try:
        h_json = k32.FindResourceW(mod, ctypes.c_wchar_p('JSON_PIPL'), ctypes.c_wchar_p('JSON'))
        check(bool(h_json), 'JSON/JSON_PIPL resource present in RECAST.8li')
        sz_json = k32.SizeofResource(mod, h_json)
        got_json = ctypes.string_at(k32.LockResource(k32.LoadResource(mod, h_json)), sz_json)
        check(got_json == pipl_json_bytes, 'embedded JSON/JSON_PIPL matches native/PiPLs.json byte-for-byte')

        h_pipl = k32.FindResourceW(mod, ctypes.c_void_p(16000), ctypes.c_wchar_p('PIPL'))
        check(bool(h_pipl), 'classic PIPL/16000 resource present in RECAST.8li')
        sz_pipl = k32.SizeofResource(mod, h_pipl)
        got_pipl = ctypes.string_at(k32.LockResource(k32.LoadResource(mod, h_pipl)), sz_pipl)
        verify_pipl_bytes(got_pipl, component)
    finally:
        k32.FreeLibrary(mod)


def main():
    pipl_json_bytes = (ROOT / 'native/PiPLs.json').read_bytes()
    component = json.loads(pipl_json_bytes.decode('utf-8'))['PiPLs'][0]
    blob = pipl_resource.build_windows_pipl(component)
    verify_pipl_bytes(blob, component)

    if len(sys.argv) > 1:
        verify_binary(Path(sys.argv[1]), pipl_json_bytes, component)

    print('ALL PASS: dual-resource PiPL contract verified offline (real PS loading still requires live verification)')


if __name__ == '__main__':
    main()
