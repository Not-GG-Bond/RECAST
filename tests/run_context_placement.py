from pathlib import Path
import subprocess,tempfile,shutil,sys
root=Path(__file__).resolve().parents[1]
build=Path(sys.argv[1]).resolve()
assert (build/'RECAST.exe').is_file()
with tempfile.TemporaryDirectory(prefix='recast-context-') as temp:
 out=Path(temp);shutil.copy2(build/'RECAST.exe',out/'RECAST.exe')
 for dll in build.glob('Microsoft.Web.WebView2.*.dll'): shutil.copy2(dll,out/dll.name)
 for case,files in {'PendingPlacement':[],'BackgroundDisplayLease':['BackgroundDisplay','PlacementPolling'],'ReturnPixels':[],'ContextPlacement':['PlacementPolling','TaskbarSizing'],'PlacementQueueScheduling':['PlacementPolling'],'PropertiesReadPolicy':['PropertiesReadPolicy'],'CanvasIndicatorVisit':['CanvasIndicatorVisit'],'ActivePlacement':[],'PlacementMotion':['PlacementMotion','PlacementPolicy','PropertiesReadPolicy'],'PlacementPolicy':[],'CropCommit':['CropCommit','PhotoshopWindow']}.items():
  exe=out/(case+'.exe');args=['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe','/nologo','/platform:x64','/r:System.Drawing.dll','/r:System.Windows.Forms.dll','/out:'+str(exe)]
  if not files: args+=['/r:'+str(out/'RECAST.exe')]
  subprocess.run(args+[str(root/'host'/(s+'.cs')) for s in files]+[str(root/'tests'/(case+'Tests.cs'))],check=True)
  subprocess.run([str(exe)]+([str(out/'profile')] if case=='PendingPlacement' else []),check=True)
