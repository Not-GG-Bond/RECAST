"""Record a disposable Photoshop canvas from before TryPlace until it settles.

The recorder is separate from COM, PhotoshopScriptGate, and the shield lock.
It records what is visible even if a different HWND takes foreground.
"""
import csv
import ctypes
from ctypes import wintypes
import json
import statistics
import time
from PIL import Image, ImageGrab

user = ctypes.windll.user32
user.GetForegroundWindow.restype = wintypes.HWND
user.GetWindowThreadProcessId.argtypes = [wintypes.HWND, ctypes.POINTER(wintypes.DWORD)]


def observe(process, folder, target):
    user.SetProcessDPIAware()
    color = (23, 138, 135) if target else (134, 71, 189)
    def matches(pixel):
        return all(abs(a-b) <= 18 for a,b in zip(pixel,color))
    deadline = time.monotonic()+100
    go = folder/'go'
    try:
        while not (folder/'ready.json').exists():
            if process.poll() is not None or time.monotonic()>deadline:
                raise RuntimeError('Photoshop fixture did not become ready')
            time.sleep(.1)
        # Ignore the guard frame from fixture creation and small color matches
        # in layer thumbnails. Require a contiguous row of actual canvas.
        while True:
            screen = ImageGrab.grab().convert('RGB')
            small = screen.resize((screen.width//8,screen.height//8),Image.Resampling.NEAREST)
            rows = []
            for y in range(small.height):
                xs=[x for x in range(small.width) if matches(small.getpixel((x,y)))]
                if len(xs)>20:
                    rows.append((y,statistics.median_low(xs[:4]),statistics.median_high(xs[-4:])))
            if len(rows)>16:
                break
            if time.monotonic()>deadline:
                raise RuntimeError('Test canvas is not visible on the captured display')
            time.sleep(.25)
        left=8*int(statistics.median(r[1] for r in rows))
        right=8*int(statistics.median(r[2] for r in rows))
        top,bottom=8*rows[1][0],8*rows[-2][0]
        box=(left,top,right,bottom)
        w,h=320,200
        def capture():
            # Capture the application chrome in the SAME graphics read as the
            # canvas. A display-wide blackout must remain a failed observation.
            upper=max(0,top-56)
            image=ImageGrab.grab(bbox=(left,upper,right,bottom),include_layered_windows=True).convert('RGB')
            chrome=image.crop((0,0,image.width,max(1,top-upper))).resize((40,4))
            frame=image.crop((0,top-upper,image.width,image.height)).resize((w,h))
            return frame,chrome
        baseline,previous_chrome=capture()
        def near(pixel,rgb,tolerance=15):
            return max(abs(a-b) for a,b in zip(pixel,rgb))<=tolerance
        points=[(x,y) for y in range(2,h-2,4) for x in range(2,w-2,4)]
        probes=[p for p in points if near(baseline.getpixel(p),(184,212,74))]
        interior=[p for p in points if near(baseline.getpixel(p),(55,118,78))]
        if min(len(probes),len(interior))<35:
            raise RuntimeError('Insufficient visible document markers')
        baseline.save(folder/'before.png')
        samples=[]; bad=0; previous=None; signatures=0
        initial_hwnd=user.GetForegroundWindow()
        with (folder/'visible.csv').open('w',newline='') as stream:
            writer=csv.writer(stream)
            writer.writerow(('utc_ms','hwnd','pid','unchanged_border','gray_border','neutral_light_border','changed_center','screen_width','screen_height','canvas_all_black','surrounding_strip_all_black'))
            go.touch()
            while process.poll() is None:
                now=time.time_ns()//1_000_000
                window=user.GetForegroundWindow()
                pid=wintypes.DWORD()
                user.GetWindowThreadProcessId(window,ctypes.byref(pid))
                frame,chrome=capture()
                pixels=[frame.getpixel(p) for p in probes]
                keep=sum(near(p,(184,212,74)) for p in pixels)/len(pixels)
                gray=sum(max(p)-min(p)<7 and max(p)<115 for p in pixels)/len(pixels)
                light=sum(max(p)-min(p)<7 and min(p)>138 for p in pixels)/len(pixels)
                inside=[frame.getpixel(p) for p in interior]
                center=inside[len(inside)//2]
                changed=sum(not near(p,(55,118,78)) for p in inside)>.9*len(inside)
                variant=sum(any(near(p,c,28) for c in ((255,69,0),(30,144,255),(255,215,0),(147,112,219),(255,255,255))) for p in inside)>.9*len(inside)
                writer.writerow((now,window,pid.value,round(keep,3),round(gray,3),round(light,3),int(changed),
                                 user.GetSystemMetrics(0),user.GetSystemMetrics(1),
                                 int(not frame.getbbox()),int(not chrome.getbbox())))
                samples.append((now,window,keep,changed,variant))
                key=(window,keep<.85,tuple(v//32 for v in center))
                if key!=previous and signatures<200:
                    frame.save(folder/('frame-%04d-%d.png'%(signatures,now)))
                    signatures+=1
                previous=key
                if keep<.85:
                    bad+=1
                if (folder/'events.csv').exists() and 'stable' in (folder/'events.csv').read_text():
                    break
                if time.monotonic()>deadline+100:
                    raise RuntimeError('No stable marker')
        events=(folder/'events.csv').read_text() if (folder/'events.csv').exists() else ''
        gaps=[b[0]-a[0] for a,b in zip(samples,samples[1:])]
        if not gaps or 'stable' not in events:
            raise RuntimeError('Observation ended before the last result stabilized')
        focus_loss=sum(s[1]!=initial_hwnd for s in samples)
        timeline={phase:int(ts) for ts,phase in csv.reader(events.splitlines())}
        arrivals=[name for name in timeline if name.startswith('placed-')]
        coverage=[]
        for index,phase in enumerate(arrivals):
            end=timeline['start-'+str(index+2)] if index+1<len(arrivals) else timeline['stable']
            interval=[s for s in samples if timeline[phase]+450<=s[0]<=end]
            if not interval:
                raise RuntimeError('No settled frames for '+phase)
            coverage.append({'phase':phase,'frames':len(interval),
                             'variantVisible':sum(s[4] for s in interval)})
        late=[s for s in samples if s[0]>=timeline[arrivals[0]]+450]
        missing_disc=sum(not s[4] for s in late) if target else 0
        report=dict(samples=len(samples),maxGapMs=max(gaps),medianGapMs=statistics.median(gaps),
                    foregroundChangedSamples=focus_loss,changedPerimeter=bad,box=box,points=len(probes),
                    changedCenterFrames=sum(s[3] for s in samples),initialWindow=initial_hwnd,
                    settledIntervals=coverage,missingFirstResultFrames=missing_disc)
        (folder/'observation.json').write_text(json.dumps(report,indent=2))
        print(report,flush=True)
        if bad or focus_loss or missing_disc or max(gaps)>200 or not target and any(s[3] for s in samples):
            raise RuntimeError('Visible canvas or foreground changed, or sampling was interrupted: '+str(folder))
        if target and not samples[-1][3]:
            raise RuntimeError('Final result was not seen in the target canvas')
    finally:
        if not go.exists():
            (folder/'abort').touch()
            go.touch()
