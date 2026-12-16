"""Exercise ordinary single-image placement against the specified release and an empty Photoshop session."""
from pathlib import Path
import os, shutil, subprocess, sys, tempfile

root = Path(__file__).resolve().parents[1]
build = Path(sys.argv[1]).resolve() if len(sys.argv)>1 else root/'dist/RECAST'
with tempfile.TemporaryDirectory(prefix='recast-capture-') as folder:
    out = Path(folder)
    for file in [build/'RECAST.exe', *build.glob('*.dll')]:
        shutil.copy2(file, out/file.name)
    exe = out/'GenerationCaptureTests.exe'
    subprocess.run(['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe','/nologo','/platform:x64',
                    '/out:'+str(exe),'/r:System.Drawing.dll','/r:System.Windows.Forms.dll',
                    '/r:'+str(out/'RECAST.exe'),str(root/'tests/GenerationCaptureTests.cs')],check=True)
    env = dict(os.environ, RECAST_DATA_DIR=str(out/'profile'), RECAST_PROPERTIES_PORT='0')
    subprocess.run([exe,out/'capture'],env=env,check=True,timeout=100)
