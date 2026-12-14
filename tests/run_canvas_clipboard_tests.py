"""Verify native clipboard payloads without overwriting the user's clipboard."""
from pathlib import Path
import shutil
import struct
import sys
import subprocess
import uuid
import zlib

root = Path(__file__).resolve().parents[1]
out = root / 'test-results' / ('clipboard-0350-' + uuid.uuid4().hex[:8])
out.mkdir()
shutil.copy2(root / 'dist/AI-Fill/PSAIFill.exe', out / 'PSAIFill.exe')
def chunk(kind, payload):
    return struct.pack('>I', len(payload)) + kind + payload + struct.pack('>I', zlib.crc32(kind + payload))
image = b'\x89PNG\r\n\x1a\n' + chunk(b'IHDR', struct.pack('>IIBBBBB', 4608, 2, 16, 6, 0, 0, 0))
image += chunk(b'IDAT', zlib.compress((b'\0' + struct.pack('>HHHH', 12345, 23456, 34567, 45678) * 4608) * 2)) + chunk(b'IEND', b'')
source = out / 'rgba16.png'
source.write_bytes(image)
exe = out / 'CanvasClipboardTests.exe'
refs = ['System.dll', 'System.Core.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll', 'System.Web.Extensions.dll', str(out / 'PSAIFill.exe')]
subprocess.run(['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe', '/nologo', '/platform:x64', '/out:' + str(exe)] + ['/r:' + ref for ref in refs] + [str(root / 'tests/CanvasClipboardTests.cs')], check=True)
result = subprocess.run([str(exe), str(source)]+sys.argv[1:], capture_output=True, timeout=25)
(out / 'clipboard.log').write_bytes(result.stdout + result.stderr)
print((result.stdout + result.stderr).decode('utf-8', errors='replace'), end='')
print('Clipboard artifacts:', out)
result.check_returncode()

# Exercise OLE's actual native representations without using SetDataObject or
# the shared clipboard. Format names in a managed DataObject are insufficient.
ole = out / 'ClipboardOleTests.exe'
subprocess.run(['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe', '/nologo', '/platform:x64', '/out:' + str(ole)] + ['/r:' + ref for ref in refs] + [str(root / 'tests/ClipboardOleTests.cs')], check=True)
native = subprocess.run([str(ole), str(out / 'ole-payload')], capture_output=True, timeout=25)
(out / 'ole.log').write_bytes(native.stdout + native.stderr)
print((native.stdout + native.stderr).decode('utf-8', errors='replace'), end='')
native.check_returncode()

# Offline reader must distinguish orientation, pixel offset and declared alpha
# data, rather than declaring compatibility from the clipboard format names.
from clipboard_payload_probe import describe_dib,compare_pixels
top = bytes((3, 2, 1, 255, 6, 5, 4, 128))
bottom = bytes((9, 8, 7, 0, 12, 11, 10, 255))
layouts = []
for header_size, compression, signed_height in ((40,3,2),(124,0,-2)):
    header = bytearray(header_size)
    struct.pack_into('<IiiHHII',header,0,header_size,2,signed_height,1,32,compression,16)
    masks=struct.pack('<III',0xff0000,0xff00,0xff)
    if header_size==124:
        header[40:52]=masks
    data=bytes(header)+(masks if header_size==40 else b'')+(bottom+top if signed_height>0 else top+bottom)
    report,pixels=describe_dib(data)
    assert pixels==top+bottom and report['alphaMin']==0 and report['alphaMax']==255
    layouts.append(report)
assert layouts[0]['normalizedBgraSha256']==layouts[1]['normalizedBgraSha256']
print('PASS: offline payload comparison normalizes actual bitfield offsets, row orientation and alpha bytes')
same=compare_pixels((layouts[0],top+bottom),(layouts[1],top+bottom))
assert same['rgbEqual'] and same['channels']['alphaOrReserved']['differentPixels']==0
other=bytearray(top+bottom);other[0]+=2;other[3]=0
delta=compare_pixels((layouts[0],top+bottom),(layouts[1],bytes(other)))
assert not delta['rgbEqual'] and delta['channels']['blue']['maxAbsoluteError']==2
assert delta['channels']['blue']['meanAbsoluteError']==.5 and delta['channels']['alphaOrReserved']['maxAbsoluteError']==255
print('PASS: saved PixPin/AI Fill comparison measures actual RGB differences separately from alpha/reserved bytes')
try:
    describe_dib(data[:-1])
except ValueError:
    print('PASS: offline payload comparison rejects truncated bitmap data')
else:
    raise AssertionError('Truncated DIB accepted')
