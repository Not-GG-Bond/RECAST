"""Read the current Windows clipboard after a click in the installed AI Fill UI."""
import ctypes as c
from ctypes import wintypes as w
import hashlib
import io
import json
from pathlib import Path
import struct
import sys

from PIL import Image

user, kernel, gdi = c.windll.user32, c.windll.kernel32, c.windll.gdi32
user.GetClipboardData.argtypes, user.GetClipboardData.restype = [w.UINT], w.HANDLE
kernel.GlobalLock.argtypes, kernel.GlobalLock.restype = [w.HANDLE], c.c_void_p
kernel.GlobalUnlock.argtypes = [w.HANDLE]
kernel.GlobalSize.argtypes, kernel.GlobalSize.restype = [w.HANDLE], c.c_size_t
gdi.GetObjectW.argtypes = [w.HANDLE, c.c_int, c.c_void_p]


class Bitmap(c.Structure):
    _fields_ = [('type', w.LONG), ('width', w.LONG), ('height', w.LONG),
                ('stride', w.LONG), ('planes', w.WORD), ('bpp', w.WORD), ('bits', c.c_void_p)]


def memory(fmt):
    handle = user.GetClipboardData(fmt)
    address = kernel.GlobalLock(handle)
    if not address:
        raise ValueError(f'Missing clipboard format {fmt}')
    try:
        return c.string_at(address, kernel.GlobalSize(handle))
    finally:
        kernel.GlobalUnlock(handle)


def read(width, height):
    if not user.OpenClipboard(None):
        raise OSError('Clipboard busy')
    try:
        seq = user.GetClipboardSequenceNumber()
        formats = []
        fmt = user.EnumClipboardFormats(0)
        while fmt:
            formats.append(fmt)
            fmt = user.EnumClipboardFormats(fmt)
        png_id = user.RegisterClipboardFormatW('PNG')
        if not {2, 8, 17, 15, png_id}.issubset(formats):
            raise ValueError(f'Incomplete clipboard formats {formats}')
        png = memory(png_id)
        drop = memory(15)
        assert struct.unpack_from('<I',drop,16)[0] != 0
        image_file = Path(drop[struct.unpack_from('<I',drop)[0]:].decode('utf-16le').rstrip('\0'))
        assert image_file.is_absolute() and image_file.read_bytes() == png
        image = Image.open(io.BytesIO(png))
        assert image.size == (width, height)
        rgb = image.convert('RGBA')
        reports = {}
        for fmt, header, compression, start in [(8,40,3,52), (17,124,0,124)]:
            dib = memory(fmt)
            fields = struct.unpack_from('<IiiHHI', dib)
            assert fields == (header, width, -height, 1, 32, compression), fields
            for x in range(0,width,max(1,width//8)):
                for y in range(0,height,max(1,height//8)):
                    r,g,b,a = rgb.getpixel((x,y))
                    off = start+4*(width*y+x)
                    assert dib[off:off+4] == bytes((b,g,r,a))
            reports[str(fmt)] = list(fields)
        bm = Bitmap()
        assert gdi.GetObjectW(user.GetClipboardData(2), c.sizeof(bm), c.byref(bm))
        assert (bm.width,bm.height,bm.bpp*bm.planes) == (width,height,32)
        return dict(sequence=seq, width=width, height=height, pngBits=png[24],
                    pixelSha256=hashlib.sha256(rgb.tobytes()).hexdigest(),
                    iccBytes=len(image.info.get('icc_profile', b'')), dib=reports, bitmapBits=32,
                    fileDropByteIdentical=True)
    finally:
        user.CloseClipboard()


if __name__ == '__main__':
    report = read(int(sys.argv[1]), int(sys.argv[2]))
    Path(sys.argv[3]).write_text(json.dumps(report, indent=2), encoding='utf-8')
    print(report)
