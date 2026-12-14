"""Real native chat lifecycle tests on an unswitched private desktop, local mock only."""
from pathlib import Path
import argparse
import ctypes
from ctypes import wintypes
import shutil
import subprocess
import uuid

ROOT = Path(__file__).resolve().parents[1]
parser = argparse.ArgumentParser()
parser.add_argument('--source', action='store_true', help='Compile current host into an isolated runtime; never modifies dist')
parser.add_argument('--runtime', type=Path, default=ROOT/'dist/AI-Fill')
parser.add_argument('--full-ui', action='store_true', help='Run the full existing chat frontend suite on the same isolated desktop')
args = parser.parse_args()
OUT = ROOT/'test-results'/('chat-lifecycle-'+uuid.uuid4().hex[:8])
OUT.mkdir(parents=True)
CSC = Path('C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe')
WEBVIEW = ROOT/'.deps/webview2'
webrefs = [WEBVIEW/'lib/net462'/name for name in ['Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll']]
if args.source:
    hostrefs = ['System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Net.Http.dll','System.Web.Extensions.dll','System.Security.dll','Microsoft.CSharp.dll','System.IO.Compression.dll','System.IO.Compression.FileSystem.dll',*webrefs]
    subprocess.run([str(CSC),'/nologo','/target:winexe','/platform:x64','/optimize+','/win32manifest:'+str(ROOT/'host/app.manifest'),'/out:'+str(OUT/'PSAIFill.exe')]+['/r:'+str(x) for x in hostrefs]+[str(x) for x in (ROOT/'host').glob('*.cs')],check=True)
else:
    shutil.copy2(args.runtime/'PSAIFill.exe',OUT/'PSAIFill.exe')
for path in webrefs:
    shutil.copy2(path,OUT/path.name)
shutil.copy2(WEBVIEW/'build/native/x64/WebView2Loader.dll',OUT/'WebView2Loader.dll')
shutil.copytree(ROOT/'web',OUT/'web')
refs = ['System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Web.Extensions.dll',OUT/'PSAIFill.exe',*webrefs]
EXE = OUT/'CodexChatLifecycleTests.exe'
subprocess.run([str(CSC),'/nologo','/platform:x64','/out:'+str(EXE)]+['/r:'+str(x) for x in refs]+[str(ROOT/'tests/CodexChatLifecycleTests.cs')],check=True)
if args.full_ui:
    for name in ('FakeCodexServer','CodexChatWindowTests'):
        subprocess.run([str(CSC),'/nologo','/platform:x64','/out:'+str(OUT/(name+'.exe'))]+['/r:'+str(x) for x in refs]+[str(ROOT/'tests'/(name+'.cs'))],check=True)
    EXE=OUT/'CodexChatWindowTests.exe'
print('ARTIFACTS:',OUT,flush=True)

user = ctypes.WinDLL('user32', use_last_error=True)
kernel = ctypes.WinDLL('kernel32', use_last_error=True)
user.GetForegroundWindow.restype = wintypes.HWND
user.CreateDesktopW.argtypes = [wintypes.LPCWSTR, wintypes.LPCWSTR, ctypes.c_void_p,
                                wintypes.DWORD, wintypes.DWORD, ctypes.c_void_p]
user.CreateDesktopW.restype = wintypes.HANDLE
user.CloseDesktop.argtypes = [wintypes.HANDLE]
kernel.CloseHandle.argtypes = [wintypes.HANDLE]
kernel.WaitForSingleObject.argtypes = [wintypes.HANDLE, wintypes.DWORD]
kernel.GetExitCodeProcess.argtypes = [wintypes.HANDLE, ctypes.POINTER(wintypes.DWORD)]
kernel.TerminateProcess.argtypes = [wintypes.HANDLE, wintypes.UINT]
kernel.CreateJobObjectW.argtypes = [ctypes.c_void_p, wintypes.LPCWSTR]
kernel.CreateJobObjectW.restype = wintypes.HANDLE
kernel.SetInformationJobObject.argtypes = [wintypes.HANDLE, ctypes.c_int, ctypes.c_void_p, wintypes.DWORD]
kernel.AssignProcessToJobObject.argtypes = [wintypes.HANDLE, wintypes.HANDLE]
kernel.ResumeThread.argtypes = [wintypes.HANDLE]

class STARTUPINFO(ctypes.Structure):
    _fields_ = [('cb', wintypes.DWORD), ('lpReserved', wintypes.LPWSTR), ('lpDesktop', wintypes.LPWSTR),
                ('lpTitle', wintypes.LPWSTR), ('dwX', wintypes.DWORD), ('dwY', wintypes.DWORD),
                ('dwXSize', wintypes.DWORD), ('dwYSize', wintypes.DWORD), ('dwXCountChars', wintypes.DWORD),
                ('dwYCountChars', wintypes.DWORD), ('dwFillAttribute', wintypes.DWORD),
                ('dwFlags', wintypes.DWORD), ('wShowWindow', wintypes.WORD), ('cbReserved2', wintypes.WORD),
                ('lpReserved2', ctypes.c_void_p), ('hStdInput', wintypes.HANDLE),
                ('hStdOutput', wintypes.HANDLE), ('hStdError', wintypes.HANDLE)]

class PROCESS_INFORMATION(ctypes.Structure):
    _fields_ = [('hProcess', wintypes.HANDLE), ('hThread', wintypes.HANDLE),
                ('dwProcessId', wintypes.DWORD), ('dwThreadId', wintypes.DWORD)]

class BASIC_LIMIT_INFORMATION(ctypes.Structure):
    _fields_ = [('PerProcessUserTimeLimit', ctypes.c_longlong), ('PerJobUserTimeLimit', ctypes.c_longlong),
                ('LimitFlags', wintypes.DWORD), ('MinimumWorkingSetSize', ctypes.c_size_t),
                ('MaximumWorkingSetSize', ctypes.c_size_t), ('ActiveProcessLimit', wintypes.DWORD),
                ('Affinity', ctypes.c_size_t), ('PriorityClass', wintypes.DWORD), ('SchedulingClass', wintypes.DWORD)]

class IO_COUNTERS(ctypes.Structure):
    _fields_ = [(name, ctypes.c_ulonglong) for name in ['ReadOperationCount', 'WriteOperationCount',
                'OtherOperationCount', 'ReadTransferCount', 'WriteTransferCount', 'OtherTransferCount']]

class EXTENDED_LIMIT_INFORMATION(ctypes.Structure):
    _fields_ = [('BasicLimitInformation', BASIC_LIMIT_INFORMATION), ('IoInfo', IO_COUNTERS),
                ('ProcessMemoryLimit', ctypes.c_size_t), ('JobMemoryLimit', ctypes.c_size_t),
                ('PeakProcessMemoryUsed', ctypes.c_size_t), ('PeakJobMemoryUsed', ctypes.c_size_t)]

kernel.CreateProcessW.argtypes = [wintypes.LPCWSTR, wintypes.LPWSTR, ctypes.c_void_p, ctypes.c_void_p,
                                 wintypes.BOOL, wintypes.DWORD, ctypes.c_void_p, wintypes.LPCWSTR,
                                 ctypes.POINTER(STARTUPINFO), ctypes.POINTER(PROCESS_INFORMATION)]
kernel.CreateProcessW.restype = wintypes.BOOL

desktop_name = 'AI-Fill-Chat-Test-' + uuid.uuid4().hex
desktop = user.CreateDesktopW(desktop_name, None, None, 0, 0x10000000, None)
if not desktop:
    raise ctypes.WinError(ctypes.get_last_error())
info = PROCESS_INFORMATION()
log = OUT / 'native.log'
job = kernel.CreateJobObjectW(None, None)
if not job:
    user.CloseDesktop(desktop)
    raise ctypes.WinError(ctypes.get_last_error())
try:
    limits = EXTENDED_LIMIT_INFORMATION()
    limits.BasicLimitInformation.LimitFlags = 0x2000  # JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
    if not kernel.SetInformationJobObject(job, 9, ctypes.byref(limits), ctypes.sizeof(limits)):
        raise ctypes.WinError(ctypes.get_last_error())
    startup = STARTUPINFO()
    startup.cb = ctypes.sizeof(startup)
    startup.lpDesktop = 'WinSta0\\' + desktop_name
    # The child writes its own log so no inheritable handles or console windows are needed.
    child_args=[str(EXE),str(OUT/'profile'),str(OUT/'FakeCodexServer.exe'),str(log)] if args.full_ui else [str(EXE),str(OUT/'profile'),str(log),desktop_name]
    command = ctypes.create_unicode_buffer(subprocess.list2cmdline(child_args))
    if not kernel.CreateProcessW(str(EXE), command, None, None, False, 0x08000004,
                                 None, str(OUT), ctypes.byref(startup), ctypes.byref(info)):
        raise ctypes.WinError(ctypes.get_last_error())
    # Start suspended so every fixture and WebView subprocess stays in our cleanup job.
    if not kernel.AssignProcessToJobObject(job, info.hProcess):
        kernel.TerminateProcess(info.hProcess, 125)
        raise ctypes.WinError(ctypes.get_last_error())
    kernel.ResumeThread(info.hThread)
    kernel.CloseHandle(info.hThread)
    info.hThread = None
    if kernel.WaitForSingleObject(info.hProcess, 65000) != 0:
        kernel.TerminateProcess(info.hProcess, 124)
        raise RuntimeError('Private-desktop chat lifecycle tests timed out; no user desktop input was sent')
    code = wintypes.DWORD()
    if not kernel.GetExitCodeProcess(info.hProcess, ctypes.byref(code)):
        raise ctypes.WinError(ctypes.get_last_error())
    if log.exists():
        print(log.read_text('utf-8-sig'), end='')
    print('INFO: test HWNDs were confined to an unswitched private desktop; no user desktop input was sent')
    if not args.full_ui:
        print('INFO: native HWND ownership and layered alpha were real; only foreground lookup was injected')
    if code.value:
        raise SystemExit(code.value)
finally:
    if info.hThread:
        kernel.CloseHandle(info.hThread)
    kernel.CloseHandle(job)
    if info.hProcess:
        kernel.CloseHandle(info.hProcess)
    user.CloseDesktop(desktop)
