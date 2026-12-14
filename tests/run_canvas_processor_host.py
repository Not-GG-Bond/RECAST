"""Actual packaged FillBar/ProcessImages on an unswitched private desktop."""
from pathlib import Path
import ctypes
from ctypes import wintypes
import shutil
import subprocess
import uuid
import hashlib
import json
import time

ROOT = Path(__file__).resolve().parents[1]
import sys
APP = Path(sys.argv[1]).resolve()
OUT = Path(sys.argv[2]).resolve()
OUT.mkdir(parents=True, exist_ok=False)
CSC = Path('C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe')
WEBVIEW = ROOT / '.deps/webview2'
refs = ['System.dll', 'System.Core.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll', 'System.Web.Extensions.dll', str((APP / 'PSAIFill.exe')),
        str(WEBVIEW / 'lib/net462/Microsoft.Web.WebView2.Core.dll'),
        str(WEBVIEW / 'lib/net462/Microsoft.Web.WebView2.WinForms.dll')]
EXE = OUT / 'bin/CanvasProcessorHostTests.exe'
EXE.parent.mkdir(parents=True, exist_ok=True)
sources = [ROOT / 'tests/CanvasProcessorHostTests.cs']
compiled = subprocess.run([str(CSC), '/nologo', '/platform:x64', '/out:' + str(EXE)] +
               ['/r:' + str(x) for x in refs] + [str(x) for x in sources], capture_output=True)
(OUT/'compile.log').write_bytes(compiled.stdout+compiled.stderr)
compiled.check_returncode()
shutil.copy2(APP / 'PSAIFill.exe', OUT/'bin/PSAIFill.exe')
import os
os.symlink(APP / 'web' if (APP/'web').exists() else ROOT/'web', OUT/'bin/web', target_is_directory=True)
os.symlink(Path('D:/AI-Fill-build-cache/candidate-0193/AI-Fill/WebView2Runtime'), OUT/'bin/WebView2Runtime', target_is_directory=True)
for name in ['Microsoft.Web.WebView2.Core.dll', 'Microsoft.Web.WebView2.WinForms.dll']:
    shutil.copy2(WEBVIEW / 'lib/net462' / name, OUT / "bin" / name)
shutil.copy2(WEBVIEW / 'build/native/x64/WebView2Loader.dll', OUT / 'bin/WebView2Loader.dll')
def sha(path):
    with path.open('rb') as stream:
        return hashlib.file_digest(stream, 'sha256').hexdigest()
web_input = APP/'web' if (APP/'web').exists() else ROOT/'web'
inputs = [Path(__file__), *sources, APP/'PSAIFill.exe', *web_input.glob('*.js'), *web_input.glob('*.html')]
(OUT/'inputs.json').write_text(json.dumps({str(p):sha(p) for p in inputs}, ensure_ascii=False, indent=2), 'utf8')

user = ctypes.WinDLL('user32', use_last_error=True)
kernel = ctypes.WinDLL('kernel32', use_last_error=True)
user.GetForegroundWindow.restype = wintypes.HWND
user.GetWindowThreadProcessId.argtypes = [wintypes.HWND, ctypes.POINTER(wintypes.DWORD)]
def foreground():
    hwnd=user.GetForegroundWindow(); pid=wintypes.DWORD()
    user.GetWindowThreadProcessId(hwnd,ctypes.byref(pid))
    return {'hwnd':int(hwnd or 0),'pid':pid.value}
foreground_samples=[foreground()]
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

desktop_name = 'AI-Fill-Focus-Test-' + uuid.uuid4().hex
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
    command = ctypes.create_unicode_buffer(subprocess.list2cmdline([str(EXE),str(log),str(OUT)]))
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
    deadline=time.monotonic()+110
    while kernel.WaitForSingleObject(info.hProcess, 100) != 0:
        now=foreground()
        if now!=foreground_samples[-1]:foreground_samples.append(now)
        if time.monotonic()>deadline:
            kernel.TerminateProcess(info.hProcess, 124)
            raise RuntimeError('Private-desktop canvas host test timed out; no user desktop input was sent')
    code = wintypes.DWORD()
    if not kernel.GetExitCodeProcess(info.hProcess, ctypes.byref(code)):
        raise ctypes.WinError(ctypes.get_last_error())
    if log.exists():
        print(log.read_text('utf-8-sig'), end='')
    print('Artifacts:', OUT)
    print('INFO: test HWNDs were confined to an unswitched private desktop; no SendInput calls')
    if code.value:
        raise SystemExit(code.value)
finally:
    (OUT/'foreground.json').write_text(json.dumps({'samples':foreground_samples,'testPid':info.dwProcessId,
        'testActivationObserved':any(p['pid']==info.dwProcessId for p in foreground_samples),
        'unswitchedPrivateDesktop':True,'sendInput':False},indent=2),'utf8')
    if info.hThread:
        kernel.CloseHandle(info.hThread)
    kernel.CloseHandle(job)
    if info.hProcess:
        kernel.CloseHandle(info.hProcess)
    user.CloseDesktop(desktop)
