"""Build and parse Windows x64 classic PIPL/16000 resources from native/PiPLs.json.

All vendor IDs, property keys, and struct layouts follow the official Adobe
Photoshop C++ SDK headers (SPPiPL.h and PIGeneral.h). Only RECAST's own metadata
from native/PiPLs.json is encoded.
"""
import struct

VENDOR_PS = 0x3842494D      # '8BIM' (PIGeneral.h: kPhotoshopSignature)
VENDOR_ADBE = 0x41444245    # 'ADBE' (SPPiPL.h: PIAdobeVendorID)
KIND_ACTIONS = 0x384C495A   # '8LIZ' (Automation / Actions plug-in module)

PROP_KIND = 0x6B696E64      # 'kind' (SPPiPL.h: PIKindProperty)
PROP_NAME = 0x6E616D65      # 'name' (PIGeneral.h: PINameProperty)
PROP_CATG = 0x63617467      # 'catg' (PIGeneral.h: PICategoryProperty)
PROP_VERS = 0x76657273      # 'vers' (PIGeneral.h: PIVersionProperty)
PROP_CMPT = 0x636D7074      # 'cmpt' (PIGeneral.h: PIComponentProperty)
PROP_WIN64 = 0x38363634     # '8664' (SPPiPL.h: PIWin64X86CodeProperty)
PROP_ENBL = 0x656E626C      # 'enbl' (PIGeneral.h: PIEnableInfoProperty)
PROP_PRST = 0x70727374      # 'prst' (PIGeneral.h: PIPersistentProperty)
PROP_ACPM = 0x4163704D      # 'AcpM' (SPPiPL.h: PIConditionalMessages)

MSG_ACCEPT_PROPERTY = 1 << 0
MSG_SKIP_SHUTDOWN = 1 << 1
MSG_PURGE_CACHE = 1 << 2
MSG_SKIP_STARTUP = 1 << 3


def _pad4(data: bytes) -> bytes:
    rem = len(data) % 4
    return data if rem == 0 else data + b'\x00' * (4 - rem)


def _pstr(text: str) -> bytes:
    raw = text.encode('ascii')
    if len(raw) > 255:
        raise ValueError('Pascal string exceeds 255 bytes: ' + text)
    return _pad4(bytes([len(raw)]) + raw)


def _cstr(text: str) -> bytes:
    return _pad4(text.encode('ascii') + b'\x00')


def _prop(vendor: int, key: int, data: bytes, prop_id: int = 0) -> bytes:
    padded = _pad4(data)
    return struct.pack('<IIII', vendor, key, prop_id, len(padded)) + padded


def build_windows_pipl(component: dict) -> bytes:
    """Encode a single Actions PiPL entry from native/PiPLs.json into Windows PIPL/16000 bytes."""
    if component.get('Kind') != 'Actions':
        raise ValueError('Only Actions PiPL kind is supported: ' + repr(component.get('Kind')))

    major = int(component.get('Version', 1))
    minor = int(component.get('SubVersion', 0))
    cmpt_ver = (
        (int(component['ComponentVersionShortNum']) << 16)
        | (int(component['ComponentVersionMinorRevNum']) << 8)
        | int(component['ComponentVersionDotRevNum'])
    )
    entry = str(component['CodeEntryPointWin64'])
    if not entry:
        raise ValueError('CodeEntryPointWin64 is required')

    props = [
        _prop(VENDOR_PS, PROP_KIND, struct.pack('<I', KIND_ACTIONS)),
        _prop(VENDOR_PS, PROP_NAME, _pstr(str(component['Name']))),
        _prop(VENDOR_PS, PROP_CATG, _pstr(str(component['Category']))),
        _prop(VENDOR_PS, PROP_VERS, struct.pack('<HH', minor, major)),
        _prop(VENDOR_PS, PROP_CMPT, struct.pack('<I', cmpt_ver) + _cstr(str(component['ComponentName']))),
        _prop(VENDOR_PS, PROP_WIN64, _cstr(entry)),
    ]

    enable_info = component.get('EnableInfo')
    if enable_info:
        props.append(_prop(VENDOR_PS, PROP_ENBL, _cstr(str(enable_info))))

    if component.get('Persistent'):
        props.append(_prop(VENDOR_PS, PROP_PRST, struct.pack('<I', 1)))

    messages = component.get('Messages')
    if isinstance(messages, dict):
        flags = 0
        if messages.get('AcceptProperty'):
            flags |= MSG_ACCEPT_PROPERTY
        if messages.get('NoShutdownRequired'):
            flags |= MSG_SKIP_SHUTDOWN
        if messages.get('PurgeCache'):
            flags |= MSG_PURGE_CACHE
        if messages.get('NoStartupRequired'):
            flags |= MSG_SKIP_STARTUP
        props.append(_prop(VENDOR_ADBE, PROP_ACPM, struct.pack('<I', flags)))

    # Windows PIPL/16000 starts with 2-byte prefix 0x0001 followed by PIPropertyList (version=0, count).
    return struct.pack('<HII', 1, 0, len(props)) + b''.join(props)


def parse_windows_pipl(data: bytes) -> dict:
    """Parse and validate a Windows PIPL/16000 resource blob."""
    if len(data) < 10:
        raise ValueError('PIPL resource truncated')
    prefix, version, count = struct.unpack_from('<HII', data, 0)
    if prefix != 1 or version != 0:
        raise ValueError(f'Unexpected PIPL header: prefix={prefix}, version={version}')
    off = 10
    entries = []
    for _ in range(count):
        if off + 16 > len(data):
            raise ValueError('Truncated PIProperty header')
        vendor, key, prop_id, plen = struct.unpack_from('<IIII', data, off)
        off += 16
        if plen % 4 != 0 or off + plen > len(data):
            raise ValueError(f'Invalid PIProperty length {plen} at offset {off}')
        val = data[off:off + plen]
        off += plen
        entries.append({
            'vendor': struct.pack('>I', vendor).decode('ascii'),
            'key': struct.pack('>I', key).decode('ascii'),
            'id': prop_id,
            'length': plen,
            'data': val,
        })
    if off != len(data):
        raise ValueError(f'Trailing bytes in PIPL: parsed {off} of {len(data)}')
    return {'prefix': prefix, 'version': version, 'count': count, 'properties': entries}
