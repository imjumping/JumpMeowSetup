// Smoke test for JumpMeowShortcut.dll — dynamically loads it and creates a .lnk.
#include <windows.h>
#include <stdio.h>

typedef int (__stdcall *CreateShortcutFn)(const wchar_t*, const wchar_t*,
    const wchar_t*, const wchar_t*, const wchar_t*);
typedef DWORD (__stdcall *GetLastErrorFn)();

int wmain(int argc, wchar_t** argv)
{
    if (argc < 3) {
        wprintf(L"usage: test_shortcut <lnkPath> <targetExe>\n");
        return 2;
    }
    const wchar_t* lnk = argv[1];
    const wchar_t* target = argv[2];

    HMODULE dll = LoadLibraryW(L"JumpMeowShortcut.dll");
    if (!dll) {
        wprintf(L"LoadLibrary failed: %lu\n", GetLastError());
        return 3;
    }
    CreateShortcutFn create = (CreateShortcutFn)GetProcAddress(dll, "JM_CreateShortcutW");
    GetLastErrorFn getErr = (GetLastErrorFn)GetProcAddress(dll, "JM_GetLastError");
    if (!create || !getErr) {
        wprintf(L"GetProcAddress failed\n");
        return 4;
    }

    int rc = create(lnk, target, L"C:\\Windows\\System32", L"", L"JumpMeow test shortcut");
    wprintf(L"JM_CreateShortcutW rc=%d lastErr=0x%08lX\n", rc, getErr());
    FreeLibrary(dll);
    return rc == 0 ? 0 : 1;
}
