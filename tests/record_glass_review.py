"""Record a bounded Photoshop test region until the operator finishes the drag/menu walkthrough."""
import argparse
import subprocess
import time
from pathlib import Path
import imageio_ffmpeg

def record(output,region):
    x,y,w,h=region
    if min(w,h)<2 or w%2 or h%2:raise ValueError('Use even capture dimensions')
    stop=output.with_suffix('.stop')
    if stop.exists() or output.exists():raise FileExistsError(output)
    args=[imageio_ffmpeg.get_ffmpeg_exe(),'-loglevel','error','-f','gdigrab','-framerate','30',
        '-offset_x',str(x),'-offset_y',str(y),'-video_size',f'{w}x{h}','-i','desktop','-c:v','libx264','-preset','veryfast',
        '-crf','16','-pix_fmt','yuv420p','-movflags','+faststart',str(output)]
    with subprocess.Popen(args,stdin=subprocess.PIPE) as proc:
        deadline=time.monotonic()+240
        while proc.poll() is None and not stop.exists() and time.monotonic()<deadline:time.sleep(.15)
        if proc.poll() is None:
            proc.communicate(b'q\n',timeout=20)
        if proc.returncode:raise subprocess.CalledProcessError(proc.returncode,args)
if __name__=='__main__':
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument('output',type=Path)
    p.add_argument('--region',nargs=4,type=int,required=True,metavar=('X','Y','W','H'))
    args=p.parse_args();record(args.output,args.region)

