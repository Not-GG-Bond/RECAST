import base64
import ctypes
import json
from pathlib import Path
import subprocess
import shutil
import sys
import threading
from http.server import ThreadingHTTPServer
from mock_api import Handler,IMAGE,REFERENCE_A,REFERENCE_B,REQUESTS

ROOT=Path(__file__).resolve().parents[1]
OUT=ROOT/'test-results'
OUT.mkdir(exist_ok=True)
if sys.argv[1:2]==['candidate']:
    raise SystemExit(subprocess.call([sys.executable,str(ROOT/'scripts/candidate_checks.py'),*sys.argv[2:]]))
CSC='C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe'
refs=['System.dll','System.Core.dll','System.Net.Http.dll','System.Drawing.dll','System.Web.Extensions.dll']
def compile_test(name,photoshop=False):
    files=[ROOT/'host/ApiClient.cs',ROOT/'host/ModelCatalog.cs',ROOT/'host/PlacementPolicy.cs',ROOT/'host/PhotoshopWindow.cs',ROOT/'tests'/name]
    if photoshop:files.extend([ROOT/'host/Photoshop.cs',ROOT/'host/PhotoshopScriptGate.cs',ROOT/'host/PhotoshopDiagnostics.cs',ROOT/'host/CaptureWaiter.cs',ROOT/'host/PhotoshopRedrawScope.cs'])
    if name=='PsdSelectionMaskTests.cs':files.append(ROOT/'host/PsdSelectionMask.cs')
    if name=='RedrawScopeTests.cs':files.append(ROOT/'host/PhotoshopRedrawScope.cs')
    if name=='OutpaintContextTests.cs':files.append(ROOT/'host/OutpaintContext.cs')
    if name=='PanelHostTests.cs':files.append(ROOT/'host/PhotoshopPanelHost.cs')
    if name in ('GenerationPlanTests.cs','ApiTests.cs'):files.append(ROOT/'host/GenerationPlan.cs')
    if name in ('ApiTests.cs','ReferenceInputTests.cs'):files.append(ROOT/'host/ReferenceInput.cs')
    if name=='ApiTests.cs':files.append(ROOT/'host/SelectionContext.cs')
    if name=='GenerationBatchTests.cs':files.append(ROOT/'host/GenerationBatch.cs')
    if name=='ExpansionBatchCountTests.cs':files.append(ROOT/'host/GenerationBatch.cs')
    if name=='GenerationProgressTests.cs':files.append(ROOT/'host/GenerationProgress.cs')
    if name=='CropCommitTests.cs':files.append(ROOT/'host/CropCommit.cs')
    exe=OUT/(Path(name).stem+'.exe')
    subprocess.run([CSC,'/nologo','/platform:x64','/out:'+str(exe)]+['/r:'+x for x in refs+['System.Windows.Forms.dll']]+[str(x) for x in files],check=True)
    return exe

def run_release_test(name,folder):
    release=ROOT/'dist/AI-Fill'
    for filename in ('PSAIFill.exe','Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll','WebView2Loader.dll'):
        shutil.copy2(release/filename,OUT/filename)
    # PSAIFill.exe contains the RECAST assembly identity; do not let an older
    # test-results/RECAST.exe win assembly resolution during the live harness.
    shutil.copy2(release/'PSAIFill.exe',OUT/'RECAST.exe')
    shutil.copytree(release/'presets',OUT/'presets',dirs_exist_ok=True)
    exe=OUT/(name+'.exe')
    settings_refs=['System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll',str(release/'PSAIFill.exe')]
    subprocess.run([CSC,'/nologo','/platform:x64','/out:'+str(exe)]+['/r:'+x for x in settings_refs]+[str(ROOT/'tests'/(name+'.cs'))],check=True)
    subprocess.run([str(exe),str(OUT/folder)],check=True)

def run_panel_settings_test():
    run_release_test('TaskbarSizingTests','taskbar-sizing')
    run_release_test('PanelSettingsTests','panel-settings-profile')

def run_variant_gallery_test():
    run_release_test('VariantPreviewTests','variant-preview')
    run_release_test('VariantGalleryTests','variant-gallery')

if len(sys.argv)>1 and sys.argv[1]=='redraw':
    import os
    redraw_env=os.environ.copy()
    redraw_env['RECAST_DATA_DIR']=str(OUT/'redraw-profile')
    subprocess.run([str(compile_test('RedrawScopeTests.cs'))],check=True,env=redraw_env)
    subprocess.run([str(compile_test('PlacementPolicyTests.cs'))],check=True)
    raise SystemExit
if len(sys.argv)>1 and sys.argv[1]=='background-placement':
    run_release_test('BackgroundPlacementTests','background-placement')
    raise SystemExit

if len(sys.argv)>1 and sys.argv[1]=='photoshop':
    exe=compile_test('PhotoshopTests.cs',True)
    subprocess.run([str(exe),str(OUT)]+sys.argv[2:],check=True)
    raise SystemExit
if len(sys.argv)>1 and sys.argv[1]=='outpaint-context':
    subprocess.run([str(compile_test('OutpaintContextTests.cs'))],check=True)
    raise SystemExit
if len(sys.argv)>1 and sys.argv[1]=='selection-mask':
    subprocess.run([str(compile_test('PsdSelectionMaskTests.cs')),str(OUT/'selection-reader')],check=True)
    raise SystemExit
if len(sys.argv)>1 and sys.argv[1]=='selection-transition':
    run_release_test('SelectionTransitionRoundtripTests','selection-transition-roundtrip')
    raise SystemExit
if len(sys.argv)>1 and sys.argv[1]=='generation-capture-packaged':
    run_release_test('GenerationCaptureTests','generation-capture-packaged')
    raise SystemExit
if len(sys.argv)>1 and sys.argv[1]=='batch-count':
    subprocess.run([str(compile_test('ExpansionBatchCountTests.cs'))],check=True)
    raise SystemExit
if len(sys.argv)>1 and sys.argv[1]=='panel':
    subprocess.run([str(compile_test('PanelHostTests.cs'))],check=True)
    subprocess.run([str(compile_test('PanelRuntimeTests.cs')),str(ROOT)],check=True)
    run_panel_settings_test()
    raise SystemExit
if len(sys.argv)>1 and sys.argv[1]=='panel-settings':
    run_panel_settings_test()
    raise SystemExit
if len(sys.argv)>1 and sys.argv[1]=='preset':
    run_release_test('ColorPresetTests','user-color-preset')
    raise SystemExit
if len(sys.argv)>1 and sys.argv[1]=='recovery':
    run_release_test('CrashRecoveryTests','crash-recovery')
    run_release_test('PropertiesBatchSafetyTests','properties-batch-safety')
    subprocess.run([str(compile_test('RedrawScopeTests.cs'))],check=True)
    subprocess.run(['node',str(ROOT/'tests/test_properties_safety.js')],check=True)
    subprocess.run(['node',str(ROOT/'tests/test_properties_render_lifecycle.js')],check=True)
    subprocess.run(['node',str(ROOT/'tests/test_properties_bootstrap.js')],check=True)
    raise SystemExit
if len(sys.argv)>1 and sys.argv[1]=='properties':
    run_release_test('PropertiesBridgeTests','properties-bridge')
    for name in ('controller','safety','render_lifecycle','bootstrap'):
        subprocess.run(['node',str(ROOT/('tests/test_properties_'+name+'.js'))],check=True)
    raise SystemExit
if len(sys.argv)>1 and sys.argv[1]=='stainless':
    subprocess.run([sys.executable,str(ROOT/'tests/run_stainless_tests.py')],check=True)
    raise SystemExit
if len(sys.argv)>1 and sys.argv[1]=='storage':
    run_panel_settings_test()
    run_variant_gallery_test()
    run_release_test('PendingPlacementTests','pending-placement')
    raise SystemExit
if len(sys.argv)>1 and sys.argv[1]=='food':
    print('SKIP: the food-retouch skill was removed; use the interface suite for retained controls and legacy draft migration.')
    raise SystemExit
if len(sys.argv)>1 and sys.argv[1]=='interface':
    subprocess.run([sys.executable,str(ROOT/'tests/run_food_ui_tests.py')],check=True)
    raise SystemExit
if len(sys.argv)>1 and sys.argv[1]=='resilience':
    subprocess.run([sys.executable,str(ROOT/'tests/run_resilience_tests.py')],check=True,timeout=60)
    raise SystemExit
if len(sys.argv)>1 and sys.argv[1]=='focus':
    subprocess.run([sys.executable,str(ROOT/'tests/run_focus_tests.py')],check=True,timeout=60)
    raise SystemExit
if len(sys.argv)>1 and sys.argv[1]=='variants':
    run_variant_gallery_test()
    raise SystemExit
if len(sys.argv)>1 and sys.argv[1]=='batch-layer':
    run_release_test('BatchLayerIntegrationTests','single-layer')
    raise SystemExit
if len(sys.argv)>1 and sys.argv[1]=='batch-commit':
    run_release_test('BatchCommitTests','batch-commit')
    raise SystemExit
if len(sys.argv)>1 and sys.argv[1]=='canvas-capture':
    run_release_test('CanvasReferenceCaptureTests','canvas-reference-native')
    raise SystemExit
if len(sys.argv)>1 and sys.argv[1]=='return':
    if not all((OUT/('patch-compose/'+name)).exists() for name in ('corrected.png','native-wide-return.png')):
        raise SystemExit('Run the default tests first to create the WebView calibration fixtures.')
    run_release_test('ReturnCompositionTests','patch-compose')
    run_release_test('ReturnRoundtripTests','return-roundtrip')
    run_release_test('NativeGeometryRoundtripTests','native-geometry')
    run_release_test('OutpaintOverlapRoundtripTests','return-outpaint-overlap')
    run_release_test('BatchLayerIntegrationTests','single-layer')
    raise SystemExit
if len(sys.argv)>1 and sys.argv[1] in ('fill','color','visual'):
    name={'fill':'FillIntegrationTests','color':'ColorIntegrationTests','visual':'SnapshotVisualTests'}[sys.argv[1]]
    exe=OUT/(name+'.exe')
    subprocess.run([CSC,'/nologo','/platform:x64','/out:'+str(exe)]+['/r:'+x for x in refs+['System.Windows.Forms.dll']]+[str(ROOT/'host'/x) for x in ['ApiClient.cs','Photoshop.cs','PhotoshopScriptGate.cs','PhotoshopDiagnostics.cs','PhotoshopWindow.cs','FillCapture.cs','SelectionRelease.cs','PhotoshopRedrawScope.cs','PsdSelectionMask.cs','PngColorProfile.cs']]+[str(ROOT/'tests'/(name+'.cs'))],check=True)
    subprocess.run([str(exe),str(OUT/'fill-regression')]+sys.argv[2:],check=True)
    raise SystemExit

fixture=OUT/'fixture.txt'
fixture.write_text('data:image/png;base64,'+base64.b64encode(IMAGE).decode())
reference_files=[]
for index,raw in enumerate((REFERENCE_A,REFERENCE_B)):
    file=OUT/('reference-'+str(index)+'.txt')
    file.write_text('data:image/png;base64,'+base64.b64encode(raw).decode())
    reference_files.append(str(file))
server=ThreadingHTTPServer(('127.0.0.1',0),Handler)
threading.Thread(target=server.serve_forever,daemon=True).start()
try:
    exe=compile_test('ApiTests.cs')
    subprocess.run([str(exe),'http://127.0.0.1:'+str(server.server_port)+'/v1',str(fixture)]+reference_files,check=True)
    assert ('edit',1) in REQUESTS and ('edit',2) in REQUESTS and ('download',True) in REQUESTS and ('mask',True) in REQUESTS
    assert ('gemini-mask',True) in REQUESTS and ('gemini-native',2) in REQUESTS
    assert ('seedream-json',1) in REQUESTS and ('seedream-json',2) in REQUESTS
    assert ('gemini-4k',True) in REQUESTS and ('seedream-4k',True) in REQUESTS
    assert ('gemini-auto-2k',True) in REQUESTS
    assert all(('gpt-explicit-size',size) in REQUESTS for size in ('4096x4096','4096x2736','2736x4096'))
    assert all(('references-'+protocol,True) in REQUESTS for protocol in ('gpt','gemini','seedream','refine'))
finally:server.shutdown()
if len(sys.argv)>1 and sys.argv[1]=='api-resolution':
    subprocess.run([str(compile_test('GenerationPlanTests.cs'))],check=True)
    raise SystemExit
plugin=ROOT/'dist/AI-Fill/AI Fill.8li'
lib=ctypes.CDLL(str(plugin))
entry=lib.AutoPluginMain
entry.argtypes=[ctypes.c_char_p,ctypes.c_char_p,ctypes.c_void_p]
entry.restype=ctypes.c_int
assert entry(b'SP Interface',b'Reload',None)==0
kernel=ctypes.WinDLL('kernel32',use_last_error=True)
kernel.FindResourceW.argtypes=[ctypes.c_void_p,ctypes.c_wchar_p,ctypes.c_wchar_p]
kernel.FindResourceW.restype=ctypes.c_void_p
assert kernel.FindResourceW(lib._handle,'JSON_PIPL','JSON')
print('PASS: x64 native plugin loads and exports PICA entry; JSON PiPL resource exists')
subprocess.run(['node','--check',str(ROOT/'web/app.js')],check=True)
subprocess.run(['node','--check',str(ROOT/'web/reference-mentions.js')],check=True)
print('PASS: frontend syntax')
subprocess.run(['node',str(ROOT/'tests/test_fill_math.js')],check=True)
subprocess.run(['node',str(ROOT/'tests/test_generation_crop_lifecycle.js')],check=True)
subprocess.run(['node',str(ROOT/'tests/test_preview_capture_fallback.js')],check=True)
subprocess.run(['node',str(ROOT/'tests/test_canvas_geometry_guards.js')],check=True)
subprocess.run(['node',str(ROOT/'tests/test_edit_context.js')],check=True)
subprocess.run(['node',str(ROOT/'tests/test_selection_context.js')],check=True)
subprocess.run(['node',str(ROOT/'tests/test_selection_transition.js')],check=True)
subprocess.run(['node',str(ROOT/'tests/test_models_ui.js')],check=True)
subprocess.run(['node',str(ROOT/'tests/test_count_draft.js')],check=True)
webview=ROOT/'.deps/webview2/lib/net462'
exe=OUT/'WebViewReferenceTests.exe'
webview_refs=[webview/'Microsoft.Web.WebView2.Core.dll',webview/'Microsoft.Web.WebView2.WinForms.dll']
subprocess.run([CSC,'/nologo','/platform:x64','/out:'+str(exe)]+['/r:'+str(x) for x in refs+['System.Windows.Forms.dll']+webview_refs]+[str(ROOT/x) for x in ['host/ApiClient.cs','host/ModelCatalog.cs','host/ReferenceInput.cs','tests/WebViewReferenceTests.cs']],check=True)
for dll in webview_refs:shutil.copy2(dll,OUT/dll.name)
shutil.copy2(ROOT/'dist/AI-Fill/WebView2Loader.dll',OUT/'WebView2Loader.dll')
subprocess.run([str(exe),str(ROOT)],check=True,timeout=60)
subprocess.run([sys.executable,str(ROOT/'tests/run_canvas_reference_tests.py')],check=True,timeout=100)
subprocess.run([sys.executable,str(ROOT/'tests/run_prompt_editing_tests.py')],check=True,timeout=95)
subprocess.run([sys.executable,str(ROOT/'tests/run_reference_mentions_tests.py')],check=True,timeout=95)
exe=OUT/'WebViewPatchTests.exe'
subprocess.run([CSC,'/nologo','/platform:x64','/out:'+str(exe)]+['/r:'+str(x) for x in refs+['System.Windows.Forms.dll']+webview_refs]+[str(ROOT/x) for x in ['host/ApiClient.cs','host/ModelCatalog.cs','host/GenerationPlan.cs','host/PsdSelectionMask.cs','tests/WebViewPatchTests.cs']],check=True)
subprocess.run([str(exe),str(ROOT)],check=True,timeout=75)
subprocess.run(['node',str(ROOT/'tests/test_image_geometry.js')],check=True)
subprocess.run(['node',str(ROOT/'tests/test_patch_match.js')],check=True)
subprocess.run(['node',str(ROOT/'tests/test_properties_controller.js')],check=True)
subprocess.run(['node',str(ROOT/'tests/test_properties_safety.js')],check=True)
subprocess.run(['node',str(ROOT/'tests/test_properties_render_lifecycle.js')],check=True)
subprocess.run(['node',str(ROOT/'tests/test_properties_bootstrap.js')],check=True)
run_release_test('PropertiesBridgeTests','properties-bridge')
subprocess.run([str(compile_test('GenerationPlanTests.cs'))],check=True)
subprocess.run([str(compile_test('OutpaintContextTests.cs'))],check=True)
subprocess.run([str(compile_test('GenerationBatchTests.cs'))],check=True)
subprocess.run([str(compile_test('ExpansionBatchCountTests.cs'))],check=True)
subprocess.run([sys.executable,str(ROOT/'tests/run_parallel_api_tests.py')],check=True,timeout=90)
subprocess.run([str(compile_test('GenerationProgressTests.cs'))],check=True)
subprocess.run([str(compile_test('ReferenceInputTests.cs')),str(fixture)],check=True)
subprocess.run([str(compile_test('PlacementPolicyTests.cs'))],check=True)
subprocess.run([str(compile_test('CaptureWaiterTests.cs',True))],check=True)
subprocess.run([str(compile_test('CropCommitTests.cs'))],check=True)
subprocess.run([sys.executable,str(ROOT/'tests/run_photoshop_response_tests.py')],check=True,timeout=30)
subprocess.run([str(compile_test('PsdSelectionMaskTests.cs')),str(OUT/'selection-reader')],check=True)
subprocess.run([str(compile_test('RedrawScopeTests.cs'))],check=True)
subprocess.run([str(compile_test('PanelHostTests.cs'))],check=True)
subprocess.run([sys.executable,str(ROOT/'tests/run_focus_tests.py')],check=True,timeout=60)
run_panel_settings_test()
run_variant_gallery_test()
run_release_test('PendingPlacementTests','pending-placement')
run_release_test('ClipboardReferenceTests','clipboard-reference')
subprocess.run([sys.executable,str(ROOT/'tests/run_resilience_tests.py')],check=True,timeout=60)
subprocess.run([sys.executable, str(ROOT/'tests/run_chat_tests.py')]+(['--background'] if '--background' in sys.argv else []), check=True)
subprocess.run([sys.executable,str(ROOT/'tests/run_chat_canvas_tests.py')],check=True,timeout=100)
if '--background' not in sys.argv:
    subprocess.run([sys.executable,str(ROOT/'tests/run_opacity_tests.py')],check=True,timeout=55)
else:
    print('SKIP: visible checkerboard opacity fixture omitted in background mode; run_opacity_tests.py checks native screen pixels separately.')
