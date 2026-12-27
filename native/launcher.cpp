#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <cstring>
#include <string>

static HMODULE module;
static bool startupHandled;
// Photoshop activates the tabbed frame when it opens a temporary PSD. A
// detached document is a separate top-level window, even in the same process.
// This listener belongs to Photoshop's own UI thread and is idle between calls.
static HWND focusListener, documentWindow, tabbedWindow;
static HHOOK activationHook;
static DWORD inputAtStart;
static UINT_PTR lease;
static constexpr wchar_t listenerClass[] = L"DesignFlowLink.DetachedDocument";
static constexpr UINT beginReturn = WM_APP + 21, endReturn = WM_APP + 22;

static bool windowClass(HWND window, const wchar_t* expected) {
    wchar_t name[80]{};
    return GetClassNameW(window, name, 80) && !lstrcmpW(name, expected);
}
static void releaseActivation() {
    if (activationHook) UnhookWindowsHookEx(activationHook);
    activationHook = nullptr;
    if (focusListener) KillTimer(focusListener, 1);
}
static LRESULT CALLBACK keepDocumentActive(int code, WPARAM next, LPARAM data) {
    if (code == HCBT_ACTIVATE && reinterpret_cast<HWND>(next) == tabbedWindow
        && GetForegroundWindow() == documentWindow) {
        LASTINPUTINFO input{sizeof(input)};
        if (GetLastInputInfo(&input) && input.dwTime == inputAtStart) return 1;
    }
    return CallNextHookEx(nullptr, code, next, data);
}
static LRESULT CALLBACK onReturnMessage(HWND window, UINT msg, WPARAM w, LPARAM l) {
    if (msg == beginReturn) {
        HWND doc = reinterpret_cast<HWND>(w), main = reinterpret_cast<HWND>(l);
        if (activationHook || doc != GetForegroundWindow() || !windowClass(doc,L"OWL.DocumentWindow")
            || !windowClass(main,L"Photoshop") || GetWindowThreadProcessId(doc,nullptr) != GetCurrentThreadId()
            || GetWindowThreadProcessId(main,nullptr) != GetCurrentThreadId()) return 0;
        LASTINPUTINFO input{sizeof(input)};
        if (!GetLastInputInfo(&input)) return 0;
        inputAtStart = input.dwTime;
        documentWindow = doc;
        tabbedWindow = main;
        activationHook = SetWindowsHookExW(WH_CBT,keepDocumentActive,nullptr,GetCurrentThreadId());
        if (!activationHook) return 0;
        if (!SetTimer(window,1,30000,nullptr)) { releaseActivation(); return 0; }
        if (++lease == 0) ++lease;
        return lease;
    }
    if ((msg == endReturn && w == lease) || (msg == WM_TIMER && w == 1)) {
        releaseActivation();
        return 0;
    }
    return DefWindowProcW(window,msg,w,l);
}
static void startListener() {
    if (focusListener) return;
    WNDCLASSW wc{};
    wc.hInstance = module;
    wc.lpszClassName = listenerClass;
    wc.lpfnWndProc = onReturnMessage;
    if (!RegisterClassW(&wc) && GetLastError() != ERROR_CLASS_ALREADY_EXISTS) return;
    std::wstring title = std::to_wstring(GetCurrentProcessId());
    focusListener = CreateWindowExW(0,listenerClass,title.c_str(),0,0,0,0,0,HWND_MESSAGE,nullptr,module,nullptr);
}
BOOL WINAPI DllMain(HINSTANCE instance, DWORD reason, LPVOID) {
    if (reason == DLL_PROCESS_ATTACH) {
        module = instance;
        DisableThreadLibraryCalls(instance);
    }
    return TRUE;
}

static bool automaticStartupEnabled() {
    wchar_t local[32768];
    DWORD count = GetEnvironmentVariableW(L"LOCALAPPDATA", local, 32768);
    if (!count || count >= 32768) return true;
    std::wstring disabled = std::wstring(local) + L"\\RECAST\\autostart.disabled";
    return GetFileAttributesW(disabled.c_str()) == INVALID_FILE_ATTRIBUTES;
}

static int launchHost(bool automatic) {
    wchar_t path[32768];
    DWORD length = GetModuleFileNameW(module, path, 32768);
    if (!length || length >= 32768) return -1;
    std::wstring folder(path);
    folder.resize(folder.find_last_of(L"\\/"));
    std::wstring exe = folder + L"\\DesignFlowLink.exe";
    std::wstring command = L"\"" + exe + L"\" --photoshop-pid " + std::to_wstring(GetCurrentProcessId());
    if (automatic) command += L" --photoshop-startup";
    STARTUPINFOW startup = {sizeof(startup)};
    PROCESS_INFORMATION process = {};
    if (!CreateProcessW(exe.c_str(), &command[0], nullptr, nullptr, FALSE, 0,
                        nullptr, folder.c_str(), &startup, &process)) {
        // Startup must never block Photoshop with a missing-file dialog.
        if (!automatic) MessageBoxW(nullptr, L"Cannot launch DesignFlowLink.exe. Copy the entire DesignFlow Link folder into Plug-Ins.", L"DesignFlow Link", MB_OK | MB_ICONERROR);
        return automatic ? 0 : -1;
    }
    CloseHandle(process.hThread);
    CloseHandle(process.hProcess);
    return 0;
}

// Photoshop PICA automation ABI: SPErr (32 bit), caller, selector, message.
extern "C" __declspec(dllexport) int __cdecl AutoPluginMain(
    const char* caller, const char* selector, void*) {
    if (!caller || !selector) return 0;
    if (!std::strcmp(caller, "SP Interface")) {
        if (!std::strcmp(selector, "Startup") && !startupHandled) {
            startupHandled = true;
            startListener();
            if (automaticStartupEnabled()) return launchHost(true);
        } else if (!std::strcmp(selector, "Shutdown")) {
            releaseActivation();
            if (focusListener) DestroyWindow(focusListener);
            focusListener = nullptr;
            UnregisterClassW(listenerClass,module);
        } else if (!std::strcmp(selector, "About")) {
            MessageBoxW(nullptr, L"RECAST\nSelection fill with your API", L"RECAST", MB_OK);
        }
        return 0;
    }
    if (!std::strcmp(caller, "PS Photoshop") && !std::strcmp(selector, "Do It")) {
        startListener();
        return launchHost(false);
    }
    return 0;
}
