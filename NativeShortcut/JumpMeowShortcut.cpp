// ==========================================================================
//  JumpMeowShortcut.dll
//
//  用原生 COM (IShellLinkW + IPersistFile) 创建真正的 Windows .lnk 快捷方式。
//
//  为什么需要它：
//    Unity 的 Mono 运行时禁用了 "Unmanaged activation is not supported"，
//    所以 C# 侧通过 WScript.Shell 的后期绑定 (Activator.CreateInstance) 创建 .lnk
//    会失败，只能退化成 .url。这里把创建逻辑放到原生 DLL 里，由原生代码去
//    CoCreateInstance，就能正常生成二进制 .lnk。
//
//  导出的是纯 C ABI，C# 侧 DllImport 调用。
//
//  编译：build_windows.bat（MSVC x64）
// ==========================================================================

#include <windows.h>
#include <shlobj.h>      // IShellLinkW, CLSID_ShellLink, IID_IShellLinkW, IPersistFile
#include <objbase.h>
#include <shlwapi.h>     // PathFileExistsW

// ---- 返回码 -------------------------------------------------------------
#define JM_OK                    0
#define JM_ERR_NULL_ARG         -1
#define JM_ERR_TARGET_MISSING   -2
#define JM_ERR_COINIT           -3
#define JM_ERR_CREATE_INSTANCE  -4
#define JM_ERR_SET_PROPS        -5
#define JM_ERR_QUERY_PERSIST    -6
#define JM_ERR_SAVE             -7

// 记录最后一次错误，方便 C# 侧写日志诊断
static DWORD g_lastError = 0;

extern "C" {

/// <summary>
/// 创建一个 Windows .lnk 快捷方式。
/// 所有字符串均为 UTF-16 (wchar_t*)。
/// 返回 JM_OK(0) 表示成功，负数表示失败（见上面的错误码）。
/// </summary>
__declspec(dllexport) int __stdcall JM_CreateShortcutW(
    const wchar_t* lnkPath,       // 要写出的 .lnk 完整路径
    const wchar_t* targetExe,     // 目标程序完整路径
    const wchar_t* workingDir,    // 工作目录，可空
    const wchar_t* iconPath,      // 图标文件 (.ico/.exe)，可空
    const wchar_t* description)   // 备注，可空
{
    g_lastError = 0;

    if (!lnkPath || !targetExe || !*lnkPath || !*targetExe) {
        g_lastError = ERROR_INVALID_PARAMETER;
        return JM_ERR_NULL_ARG;
    }
    if (!PathFileExistsW(targetExe)) {
        g_lastError = ERROR_FILE_NOT_FOUND;
        return JM_ERR_TARGET_MISSING;
    }

    HRESULT hr = CoInitializeEx(NULL, COINIT_APARTMENTTHREADED);
    // S_FALSE 表示 COM 已经初始化过，属于正常情况，退出时仍需配对 CoUninitialize
    if (FAILED(hr) && hr != RPC_E_CHANGED_MODE) {
        g_lastError = (DWORD)hr;
        return JM_ERR_COINIT;
    }
    bool needUninit = SUCCEEDED(hr);   // RPC_E_CHANGED_MODE 时不要由我们反初始化

    int result = JM_OK;
    IShellLinkW* shellLink = NULL;
    IPersistFile* persist = NULL;

    do {
        hr = CoCreateInstance(CLSID_ShellLink, NULL, CLSCTX_INPROC_SERVER,
                              IID_IShellLinkW, (void**)&shellLink);
        if (FAILED(hr) || !shellLink) {
            g_lastError = (DWORD)hr;
            result = JM_ERR_CREATE_INSTANCE;
            break;
        }

        hr = shellLink->SetPath(targetExe);
        if (SUCCEEDED(hr) && workingDir && *workingDir)
            hr = shellLink->SetWorkingDirectory(workingDir);
        if (SUCCEEDED(hr) && description && *description)
            hr = shellLink->SetDescription(description);
        if (SUCCEEDED(hr) && iconPath && *iconPath)
            hr = shellLink->SetIconLocation(iconPath, 0);

        if (FAILED(hr)) {
            g_lastError = (DWORD)hr;
            result = JM_ERR_SET_PROPS;
            break;
        }

        hr = shellLink->QueryInterface(IID_IPersistFile, (void**)&persist);
        if (FAILED(hr) || !persist) {
            g_lastError = (DWORD)hr;
            result = JM_ERR_QUERY_PERSIST;
            break;
        }

        // fRemember = TRUE：保存并把它设为当前文件
        hr = persist->Save(lnkPath, TRUE);
        if (FAILED(hr)) {
            g_lastError = (DWORD)hr;
            result = JM_ERR_SAVE;
            break;
        }
    } while (0);

    if (persist)   persist->Release();
    if (shellLink) shellLink->Release();
    if (needUninit) CoUninitialize();

    return result;
}

/// <summary>返回最后一次调用的 Windows 错误码 / HRESULT。</summary>
__declspec(dllexport) DWORD __stdcall JM_GetLastError()
{
    return g_lastError;
}

/// <summary>返回 DLL 版本号字符串，用于探测插件是否可用。</summary>
__declspec(dllexport) const char* __stdcall JM_Version()
{
    return "JumpMeowShortcut 1.0";
}

} // extern "C"
