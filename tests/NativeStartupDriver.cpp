#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <cwchar>
int wmain(int argc,wchar_t** argv){
    if(argc!=3)return 2;
    auto library=LoadLibraryW(argv[1]);if(!library)return 3;
    auto entry=reinterpret_cast<int(__cdecl*)(const char*,const char*,void*)>(GetProcAddress(library,"AutoPluginMain"));if(!entry)return 4;
    int result=0;
    if(!std::wcscmp(argv[2],L"startup") || !std::wcscmp(argv[2],L"both")){
        result|=entry("SP Interface","Startup",nullptr);
        result|=entry("SP Interface","Startup",nullptr);
    }
    if(!std::wcscmp(argv[2],L"manual") || !std::wcscmp(argv[2],L"both"))result|=entry("PS Photoshop","Do It",nullptr);
    result|=entry("SP Interface","Shutdown",nullptr);
    FreeLibrary(library);return result;
}
