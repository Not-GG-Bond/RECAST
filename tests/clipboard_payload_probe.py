"""Save native clipboard payloads for a same-image PixPin/AI Fill comparison.

Nothing is read at import. Capture requires --foreground-available and never
writes the clipboard. `compare` works exclusively from previously saved files.
"""
import argparse
import ctypes as c
from ctypes import wintypes as w
import hashlib
import json
from pathlib import Path
import struct


def describe_dib(raw):
    if len(raw) < 40:
        raise ValueError('Truncated bitmap header')
    header, width, height, planes, bits, compression, image_bytes = struct.unpack_from('<IiiHHII', raw)
    if header not in (40, 108, 124) or width < 1 or not height or planes != 1 or bits != 32 or compression not in (0, 3):
        raise ValueError(f'Unsupported DIB layout: {(header,width,height,planes,bits,compression)}')
    start = header + (12 if header == 40 and compression == 3 else 0)
    stride = width * 4
    if len(raw) < start + stride * abs(height):
        raise ValueError('Truncated bitmap pixels')
    rows = [raw[start+y*stride:start+(y+1)*stride] for y in range(abs(height))]
    if height > 0:
        rows.reverse()
    bgra = b''.join(rows)
    alpha = bgra[3::4]
    mask_offset = 40
    masks = list(struct.unpack_from('<III', raw, mask_offset)) if compression == 3 or header >= 108 else []
    return dict(header=header,width=width,height=abs(height),topDown=height<0,bits=bits,
                compression=compression,stride=stride,pixelOffset=start,declaredImageBytes=image_bytes,
                masks=masks,alphaMin=min(alpha),alphaMax=max(alpha),
                alphaZero=alpha.count(0),alphaOpaque=alpha.count(255),
                normalizedBgraSha256=hashlib.sha256(bgra).hexdigest()), bgra


def capture(folder):
    user, kernel, gdi = c.WinDLL('user32',use_last_error=True),c.WinDLL('kernel32'),c.WinDLL('gdi32')
    user.GetClipboardData.argtypes,user.GetClipboardData.restype=[w.UINT],w.HANDLE
    user.GetClipboardFormatNameW.argtypes=[w.UINT,w.LPWSTR,c.c_int]
    user.OpenClipboard.argtypes,user.CloseClipboard.argtypes=[w.HWND],[]
    kernel.GlobalLock.argtypes,kernel.GlobalLock.restype=[w.HANDLE],c.c_void_p
    kernel.GlobalUnlock.argtypes=[w.HANDLE]
    kernel.GlobalSize.argtypes,kernel.GlobalSize.restype=[w.HANDLE],c.c_size_t
    gdi.GetDIBits.argtypes=[w.HDC,w.HBITMAP,w.UINT,w.UINT,c.c_void_p,c.c_void_p,w.UINT]
    gdi.GetObjectW.argtypes=[w.HANDLE,c.c_int,c.c_void_p]
    gdi.CreateCompatibleDC.argtypes,gdi.CreateCompatibleDC.restype=[w.HDC],w.HDC
    gdi.DeleteDC.argtypes=[w.HDC]
    class Bitmap(c.Structure):
        _fields_=[('type',w.LONG),('width',w.LONG),('height',w.LONG),('stride',w.LONG),('planes',w.WORD),('bits',w.WORD),('pixels',c.c_void_p)]
    folder=Path(folder);folder.mkdir(parents=True,exist_ok=False)
    if not user.OpenClipboard(None):
        raise OSError('Clipboard busy; no data changed')
    result={'sequence':user.GetClipboardSequenceNumber(),'formats':[],'rasters':{}}
    try:
        fmt=user.EnumClipboardFormats(0)
        while fmt:
            label=c.create_unicode_buffer(256);user.GetClipboardFormatNameW(fmt,label,len(label))
            name=label.value or {2:'CF_BITMAP',8:'CF_DIB',17:'CF_DIBV5',15:'CF_HDROP'}.get(fmt,str(fmt))
            result['formats'].append({'id':fmt,'name':name})
            if fmt in (8,17) or name in ('PNG','image/png'):
                handle=user.GetClipboardData(fmt);ptr=kernel.GlobalLock(handle)
                if not ptr:raise OSError(f'Cannot lock {name}')
                try:raw=c.string_at(ptr,kernel.GlobalSize(handle))
                finally:kernel.GlobalUnlock(handle)
                filename=f'format-{fmt}.bin';(folder/filename).write_bytes(raw)
                if fmt in (8,17):result['rasters'][name]=describe_dib(raw)[0]
            elif fmt==2:
                handle=user.GetClipboardData(fmt);bm=Bitmap()
                if not gdi.GetObjectW(handle,c.sizeof(bm),c.byref(bm)):raise OSError('Cannot inspect HBITMAP')
                header=c.create_string_buffer(40)
                struct.pack_into('<IiiHHII',header,0,40,bm.width,-bm.height,1,32,0,bm.width*bm.height*4)
                data=c.create_string_buffer(bm.width*bm.height*4);dc=gdi.CreateCompatibleDC(None)
                try:
                    if gdi.GetDIBits(dc,handle,0,bm.height,data,header,0)!=bm.height:raise OSError('Cannot read HBITMAP pixels')
                finally:gdi.DeleteDC(dc)
                raw=header.raw+data.raw;(folder/'bitmap-as-dib.bin').write_bytes(raw)
                result['rasters'][name]=dict(describe_dib(raw)[0],reportedBits=bm.planes*bm.bits)
            fmt=user.EnumClipboardFormats(fmt)
        if user.GetClipboardSequenceNumber()!=result['sequence']:raise OSError('Clipboard changed while sampling')
    finally:user.CloseClipboard()
    (folder/'report.json').write_text(json.dumps(result,indent=2),encoding='utf-8')
    return result


def compare(left,right):
    reports=[json.loads((Path(p)/'report.json').read_text('utf-8')) for p in (left,right)]
    def raster(folder,report,name):
        filename='bitmap-as-dib.bin' if name=='CF_BITMAP' else next((f"format-{f['id']}.bin" for f in report['formats'] if f['name']==name),None)
        if not filename:return None
        path=Path(folder)/filename
        if not path.exists():return None
        return describe_dib(path.read_bytes())
    comparisons={}
    for name in ('CF_DIB','CF_DIBV5','CF_BITMAP'):
        first,second=[raster(folder,report,name) for folder,report in zip((left,right),reports)]
        if first is None or second is None:
            comparisons[name]={'status':'missing-payload'}
            continue
        comparisons[name]=compare_pixels(first,second)
    return {'formats':[[f['name'] for f in r['formats']] for r in reports],
            'rasters':{name:[r['rasters'].get(name) for r in reports] for name in ('CF_DIB','CF_DIBV5','CF_BITMAP')},
            'pixelComparison':comparisons,
            'note':'Matching headers or hashes alone do not prove Feishu paste. Verify the client image preview separately.'}


def compare_pixels(first,second):
    """Compare actual decoded rows, keeping RGB and reserved/alpha bytes apart."""
    from PIL import Image,ImageChops
    shapes=[(entry[0]['width'],entry[0]['height']) for entry in (first,second)]
    if shapes[0]!=shapes[1]:return {'status':'different-size','sizes':shapes}
    images=[Image.frombytes('RGBA',shapes[0],entry[1],'raw','BGRA') for entry in (first,second)]
    histogram=ImageChops.difference(*images).histogram()
    pixels=shapes[0][0]*shapes[0][1]
    channels={}
    for channel,name in enumerate(('red','green','blue','alphaOrReserved')):
        counts=histogram[channel*256:(channel+1)*256]
        channels[name]={'meanAbsoluteError':round(sum(i*n for i,n in enumerate(counts))/pixels,6),
                        'maxAbsoluteError':max(i for i,n in enumerate(counts) if n),
                        'differentPixels':pixels-counts[0]}
    return {'status':'compared','size':shapes[0],'channels':channels,
            'rgbEqual':all(channels[name]['maxAbsoluteError']==0 for name in ('red','green','blue')),
            'note':'A fourth byte is not proof of declared alpha in every DIB/HBITMAP contract.'}


if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__);sub=parser.add_subparsers(dest='command',required=True)
    sample=sub.add_parser('capture');sample.add_argument('folder');sample.add_argument('--foreground-available',action='store_true',required=True)
    diff=sub.add_parser('compare');diff.add_argument('pixpin');diff.add_argument('ai_fill')
    args=parser.parse_args()
    print(json.dumps(capture(args.folder) if args.command=='capture' else compare(args.pixpin,args.ai_fill),indent=2))
