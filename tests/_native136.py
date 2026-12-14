"""Exercise the native caret reference picker on an unswitched private desktop."""
from pathlib import Path
import ctypes
from ctypes import wintypes
import shutil
import subprocess
import uuid
import sys

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / 'test-results/taskbar-flash-136' / ('production-' + sys.argv[1])
HOST = ROOT / 'dist/AI-Fill/PSAIFill.exe'
OUT.mkdir(parents=True, exist_ok=True)
CSC = Path('C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe')
WEBVIEW = ROOT / '.deps/webview2'
refs = ['System.dll', 'System.Core.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll', 'System.Web.Extensions.dll', str(HOST),
        str(WEBVIEW / 'lib/net462/Microsoft.Web.WebView2.Core.dll'),
        str(WEBVIEW / 'lib/net462/Microsoft.Web.WebView2.WinForms.dll')]
EXE = OUT / 'ReferenceMentionPopupTests.exe'
sources = [ROOT/'test-results/taskbar-flash-136/NativeReplay.cs']
subprocess.run([str(CSC), '/nologo', '/platform:x64', '/out:' + str(EXE)] +
               ['/r:' + str(x) for x in refs] + [str(x) for x in sources], check=True)
shutil.copy2(HOST, OUT/'PSAIFill.exe')
shutil.copytree(ROOT/'dist/AI-Fill/web', OUT/'web', dirs_exist_ok=True)
if sys.argv[1]=='after':
    shutil.copy2(ROOT/'web/taskbar-layout.js', OUT/'web/taskbar-layout.js')
    shutil.copy2(ROOT/'web/taskbar-resting.js', OUT/'web/taskbar-resting.js')
    shutil.copy2(ROOT/'design/ios27/channel-picker.js', OUT/'web/channel-picker.js')
    shutil.copy2(ROOT/'design/ios27/taskbar.css', OUT/'web/taskbar.css')
for name in ['Microsoft.Web.WebView2.Core.dll', 'Microsoft.Web.WebView2.WinForms.dll']:
    shutil.copy2(WEBVIEW / 'lib/net462' / name, OUT / name)
shutil.copy2(WEBVIEW / 'build/native/x64/WebView2Loader.dll', OUT / 'WebView2Loader.dll')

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
    command = ctypes.create_unicode_buffer(subprocess.list2cmdline([str(EXE), str(ROOT), str(OUT), str(log)]))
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
    if kernel.WaitForSingleObject(info.hProcess, 85000) != 0:
        kernel.TerminateProcess(info.hProcess, 124)
        raise RuntimeError('Private-desktop reference picker tests timed out; no user desktop input was sent')
    code = wintypes.DWORD()
    if not kernel.GetExitCodeProcess(info.hProcess, ctypes.byref(code)):
        raise ctypes.WinError(ctypes.get_last_error())
    if (OUT/'replay.log').exists():
        print((OUT/'replay.log').read_text('utf-8-sig'), end='')
    if log.exists():
        print(log.read_text('utf-8-sig'), end='')
    print('Artifacts:', OUT)
    print('INFO: test HWNDs were confined to an unswitched private desktop; no SendInput calls')
    if code.value:
        raise SystemExit(code.value)
finally:
    if info.hThread:
        kernel.CloseHandle(info.hThread)
    kernel.CloseHandle(job)
    if info.hProcess:
        kernel.CloseHandle(info.hProcess)
    user.CloseDesktop(desktop)
