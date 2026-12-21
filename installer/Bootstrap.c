// Native x64 entry point. It may run before a usable CLR or WebView is present.
// No network, child processes or writes occur during component detection.
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <shlobj.h>
#include <commctrl.h>
#include <strsafe.h>
#include <objbase.h>
#include <winhttp.h>
#include "BootstrapLogic.h"

#define CAPACITY 1024
// Match Setup.cs ExistingInstall. This only decides which page asks about the
// desktop. The managed installer independently checks for an existing install.
static BOOL ExistingInstall(LPCWSTR profile) {
    static LPCWSTR const names[] = {L"Shixi.exe", L"Uninstall.exe"};
    for (unsigned i = 0; i < ARRAYSIZE(names); ++i) {
        WCHAR path[CAPACITY];
        if (FAILED(StringCchPrintfW(path, ARRAYSIZE(path), L"%s\\Programs\\Shixi\\%s", profile, names[i])))
            continue;
        DWORD attr = GetFileAttributesW(path);
        if (attr != INVALID_FILE_ATTRIBUTES && !(attr & FILE_ATTRIBUTE_DIRECTORY)) return TRUE;
    }
    return FALSE;
}

static void DesktopOption(TASKDIALOGCONFIG *ui, BOOL update) {
    if (update) return;
    ui->pszVerificationText = L"在桌面创建快捷方式";
    ui->dwFlags |= TDF_VERIFICATION_FLAG_CHECKED;
}

static BOOL SetHint(LPCWSTR name, LPCWSTR value) {
    return SetEnvironmentVariableW(name, value) || (!value && GetLastError() == ERROR_ENVVAR_NOT_FOUND);
}

// Only the embedded child inherits these one-shot hints. No desktop choice was
// made on upgrades or when the runtime dialog was unnecessary.
static DWORD StartManaged(LPCWSTR exe, LPCWSTR directory, BOOL confirmed, BOOL update,
                          BOOL desktop, PROCESS_INFORMATION *pi) {
    WCHAR command[CAPACITY + 40];
    if (FAILED(StringCchPrintfW(command, ARRAYSIZE(command), L"\"%s\"%s", exe,
        confirmed ? L" /setup-confirmed" : L""))) return ERROR_FILENAME_EXCED_RANGE;
    STARTUPINFOW startup = {0};
    startup.cb = sizeof(startup);
    LPCWSTR choice = confirmed && !update ? (desktop ? L"1" : L"0") : NULL;
    BOOL launched = SetHint(L"SHIXI_SETUP_DESKTOP", choice) &&
        SetHint(L"SHIXI_SETUP_CONFIRMED", confirmed ? L"1" : NULL) &&
        CreateProcessW(exe, command, NULL, NULL, FALSE, 0, NULL, directory, &startup, pi);
    DWORD result = launched ? ERROR_SUCCESS : GetLastError();
    SetEnvironmentVariableW(L"SHIXI_SETUP_CONFIRMED", NULL);
    SetEnvironmentVariableW(L"SHIXI_SETUP_DESKTOP", NULL);
    return result;
}

static LPCWSTR FailureAdvice(DWORD code) {
    if (code == ERROR_INVALID_IMAGE_HASH || code == ERROR_BAD_EXE_FORMAT)
        return L"安装文件未通过验证。请检查系统日期和 Windows 更新，重新下载后再试。";
    if (code == ERROR_HANDLE_EOF || code == ERROR_BAD_LENGTH ||
        (code >= WINHTTP_ERROR_BASE && code <= WINHTTP_ERROR_LAST))
        return L"下载 Windows 组件失败。请检查网络连接，稍后重新打开安装包。";
    if (code == ERROR_DISK_FULL || code == ERROR_HANDLE_DISK_FULL || code == ERROR_WRITE_FAULT)
        return L"无法写入安装文件。请确认系统盘有足够的可用空间，再重新打开安装包。";
    if (code == ERROR_ACCESS_DENIED)
        return L"Windows 拒绝了安装请求。请确认当前账户有安装权限，再重新打开安装包。";
    return L"请检查网络连接、Windows 更新和系统盘可用空间，再重新打开安装包。";
}

#ifndef SX_BOOTSTRAP_TEST
#include "SetupInfo.h"

#define INSTALL_BUTTON 102
#define MANAGED_RESOURCE 412
static WCHAR folder[CAPACITY];
static DWORD initial;
static HANDLE worker, cancel;
static SRWLOCK lock = SRWLOCK_INIT;
static WCHAR activity[384];
static int percent = -1;
static BOOL closing;

static void Report(LPCWSTR text, int progress) {
    AcquireSRWLockExclusive(&lock);
    StringCchCopyW(activity, ARRAYSIZE(activity), text ? text : L"");
    percent = progress;
    ReleaseSRWLockExclusive(&lock);
}

static DWORD WINAPI Prepare(void *arg) {
    (void)arg;
    return PrepareRuntimes(initial, folder, cancel, Report);
}

static HRESULT CALLBACK DialogEvent(HWND wnd, UINT event, WPARAM id, LPARAM lp, LONG_PTR param) {
    (void)lp; (void)param;
    switch (event) {
    case TDN_CREATED:
        SendMessageW(wnd, TDM_SET_PROGRESS_BAR_POS, 0, 0);
        break;
    case TDN_BUTTON_CLICKED:
        if (closing) return S_OK;
        if (worker) {
            if (id != INSTALL_BUTTON) {
                SetEvent(cancel);
                SendMessageW(wnd, TDM_ENABLE_BUTTON, IDCANCEL, FALSE);
                SendMessageW(wnd, TDM_SET_ELEMENT_TEXT, TDE_CONTENT,
                    (LPARAM)L"正在取消。已交给 Windows 的安装步骤可能需要先完成。");
            }
            return S_FALSE;
        }
        if (id == INSTALL_BUTTON) {
            Report(L"正在检查 Windows 组件…", -1);
            worker = CreateThread(NULL, 0, Prepare, NULL, 0, NULL);
            if (!worker) return S_OK;
            SendMessageW(wnd, TDM_ENABLE_BUTTON, INSTALL_BUTTON, FALSE);
            SendMessageW(wnd, TDM_SET_ELEMENT_TEXT, TDE_MAIN_INSTRUCTION, (LPARAM)L"正在准备时汐");
            return S_FALSE;
        }
        break;
    case TDN_TIMER:
        if (!worker) break;
        if (WaitForSingleObject(worker, 0) == WAIT_OBJECT_0) {
            closing = TRUE;
            SendMessageW(wnd, TDM_ENABLE_BUTTON, IDCANCEL, TRUE);
            SendMessageW(wnd, TDM_CLICK_BUTTON, IDCANCEL, 0);
        } else if (WaitForSingleObject(cancel, 0) == WAIT_TIMEOUT) {
            WCHAR line[ARRAYSIZE(activity)];
            AcquireSRWLockShared(&lock);
            StringCchCopyW(line, ARRAYSIZE(line), activity);
            int p = percent;
            ReleaseSRWLockShared(&lock);
            static int last = -2;
            static WCHAR prior[ARRAYSIZE(activity)];
            if (lstrcmpW(line, prior)) {
                StringCchCopyW(prior, ARRAYSIZE(prior), line);
                SendMessageW(wnd, TDM_SET_ELEMENT_TEXT, TDE_CONTENT, (LPARAM)line);
            }
            if ((p < 0) != (last == -1) || last == -2) {
                SendMessageW(wnd, TDM_SET_MARQUEE_PROGRESS_BAR, p < 0, 0);
                SendMessageW(wnd, TDM_SET_PROGRESS_BAR_MARQUEE, p < 0, 45);
            }
            if (p >= 0 && p <= 100 && p != last)
                SendMessageW(wnd, TDM_SET_PROGRESS_BAR_POS, p, 0);
            last = p;
        }
        break;
    }
    return S_OK;
}

static DWORD AskAndPrepare(HINSTANCE instance, BOOL update, BOOL *desktop) {
    const TASKDIALOG_BUTTON buttons[] = {{INSTALL_BUTTON,update ? L"安装组件并继续" : L"安装并打开"},{IDCANCEL,L"取消"}};
    TASKDIALOGCONFIG ui = {0};
    WCHAR body[1040];
    LPCWSTR names = initial == (SX_WEB | SX_NET) ? L".NET Framework 4.8 和 WebView2" :
        (initial & SX_NET ? L".NET Framework 4.8" : L"WebView2");
    if (FAILED(StringCchPrintfW(body, ARRAYSIZE(body),
        L"此电脑缺少 %s。点击「%s」后会从微软下载并安装所需组件，按微软许可条款使用。Windows 可能会要求授权或重启。\n\n"
        L"首次安装还会从 %s 下载约 %u MiB 的离线语音模型和应用文件。日程保存在本机。\n\n%s",
        names, buttons[0].pszButtonText, SX_HOST, (unsigned)SX_MIB,
        update ? L"请在下一步确认更新选项。" : L"装好后自动打开。下次可从「开始」菜单打开。默认每天检查一次官网，只提示新版本，可在「软件更新」中关闭。")))
        return ERROR_INVALID_PARAMETER;
    cancel = CreateEventW(NULL, TRUE, FALSE, NULL);
    if (!cancel) return ERROR_NOT_ENOUGH_MEMORY;
    ui.cbSize = sizeof(ui);
    ui.hInstance = instance;
    ui.dwFlags = TDF_ALLOW_DIALOG_CANCELLATION | TDF_USE_HICON_MAIN |
        TDF_SHOW_PROGRESS_BAR | TDF_CALLBACK_TIMER | TDF_SIZE_TO_CONTENT;
    ui.pszWindowTitle = L"安装时汐  " SX_VERSION;
    ui.hMainIcon = LoadIconW(instance, MAKEINTRESOURCEW(1));
    ui.pszMainInstruction = update ? L"更新时汐前需要安装系统组件" : L"准备安装时汐";
    ui.pszContent = body;
    ui.pButtons = buttons;
    ui.cButtons = ARRAYSIZE(buttons);
    ui.nDefaultButton = INSTALL_BUTTON;
    ui.pfCallback = DialogEvent;
    DesktopOption(&ui, update);
    int clicked = 0;
    HRESULT hr = TaskDialogIndirect(&ui, &clicked, NULL, update ? NULL : desktop);
    DWORD result = FAILED(hr) ? ERROR_INVALID_FUNCTION : ERROR_CANCELLED;
    if (worker) {
        if (!closing) SetEvent(cancel);
        WaitForSingleObject(worker, INFINITE);
        if (!GetExitCodeThread(worker, &result)) result = ERROR_INSTALL_FAILURE;
        if (!closing && result == ERROR_SUCCESS) result = ERROR_CANCELLED;
        CloseHandle(worker);
    } else if (clicked == INSTALL_BUTTON) result = ERROR_NOT_ENOUGH_MEMORY;
    CloseHandle(cancel);
    return FAILED(hr) && result == ERROR_SUCCESS ? ERROR_INVALID_FUNCTION : result;
}

static DWORD MakeFolder(BOOL *update) {
    GUID guid;
    WCHAR token[42];
    PWSTR profile = NULL;
    if (FAILED(SHGetKnownFolderPath(&FOLDERID_LocalAppData, 0, NULL, &profile)))
        return ERROR_PATH_NOT_FOUND;
    *update = initial && ExistingInstall(profile);
    HRESULT hr = CoCreateGuid(&guid);
    if (SUCCEEDED(hr) && StringFromGUID2(&guid, token, ARRAYSIZE(token)) > 0)
        hr = StringCchPrintfW(folder, ARRAYSIZE(folder), L"%s\\Shixi-Install-%s", profile, token);
    else hr = E_FAIL;
    CoTaskMemFree(profile);
    if (FAILED(hr) || lstrlenW(folder) > MAX_PATH - 52) return ERROR_FILENAME_EXCED_RANGE;
    // New per-user directory, never a preexisting path or a shell search result.
    if (!CreateDirectoryW(folder, NULL)) return GetLastError();
    return ERROR_SUCCESS;
}

static DWORD LaunchSetup(HINSTANCE instance, BOOL confirmed, BOOL update, BOOL desktop, DWORD *childCode) {
    HRSRC resource = FindResourceW(instance, MAKEINTRESOURCEW(MANAGED_RESOURCE), RT_RCDATA);
    if (!resource) return ERROR_RESOURCE_DATA_NOT_FOUND;
    const DWORD size = SizeofResource(instance, resource);
    const BYTE *bytes = (const BYTE *)LockResource(LoadResource(instance, resource));
    if (!bytes || size < 2 || bytes[0] != 'M' || bytes[1] != 'Z') return ERROR_BAD_EXE_FORMAT;
    WCHAR exe[CAPACITY];
    if (FAILED(StringCchPrintfW(exe, ARRAYSIZE(exe), L"%s\\ShixiSetup.exe", folder)))
        return ERROR_FILENAME_EXCED_RANGE;
    HANDLE file = CreateFileW(exe, GENERIC_WRITE, 0, NULL, CREATE_NEW, FILE_ATTRIBUTE_NORMAL, NULL);
    if (file == INVALID_HANDLE_VALUE) return GetLastError();
    DWORD written = 0;
    BOOL saved = WriteFile(file, bytes, size, &written, NULL) && written == size && FlushFileBuffers(file);
    CloseHandle(file);
    DWORD result = ERROR_WRITE_FAULT;
    if (saved) {
        PROCESS_INFORMATION pi = {0};
        result = StartManaged(exe, folder, confirmed, update, desktop, &pi);
        if (result == ERROR_SUCCESS) {
            CloseHandle(pi.hThread);
            if (WaitForSingleObject(pi.hProcess, INFINITE) != WAIT_OBJECT_0 ||
                !GetExitCodeProcess(pi.hProcess, childCode)) result = ERROR_INSTALL_FAILURE;
            CloseHandle(pi.hProcess);
        }
    }
    DeleteFileW(exe);
    return result;
}

int WINAPI wWinMain(HINSTANCE instance, HINSTANCE previous, PWSTR args, int show) {
    (void)previous; (void)args; (void)show;
    SetDefaultDllDirectories(LOAD_LIBRARY_SEARCH_SYSTEM32);
    HRESULT apartment = CoInitializeEx(NULL, COINIT_APARTMENTTHREADED);
    INITCOMMONCONTROLSEX cc = {sizeof(cc), ICC_PROGRESS_CLASS | ICC_STANDARD_CLASSES};
    InitCommonControlsEx(&cc);
    initial = SxMissing();
    DWORD childCode = 0;
    BOOL update = FALSE, desktop = FALSE;
    DWORD result = MakeFolder(&update);
    if (result == ERROR_SUCCESS) {
        if (initial) result = AskAndPrepare(instance, update, &desktop);
        if (result == ERROR_SUCCESS) result = LaunchSetup(instance, initial != 0, update, desktop, &childCode);
        RemoveDirectoryW(folder);
    }
    if (SUCCEEDED(apartment)) CoUninitialize();
    if (result == ERROR_SUCCESS) return (int)childCode;
    if (result == ERROR_SUCCESS_REBOOT_REQUIRED || result == ERROR_SUCCESS_REBOOT_INITIATED) {
        MessageBoxW(NULL, L"Windows 需要重启才能完成组件安装。请保存手头的工作，重启后再次打开本安装包。", L"安装时汐", MB_OK | MB_ICONINFORMATION);
    } else if (result != ERROR_CANCELLED && result != ERROR_INSTALL_USEREXIT) {
        WCHAR message[512];
        StringCchPrintfW(message, ARRAYSIZE(message),
            L"%s\n\n已装好的组件会保留。错误代码 %lu", FailureAdvice(result), result);
        MessageBoxW(NULL, message, L"时汐 · 安装未完成", MB_OK | MB_ICONWARNING);
    }
    return (int)result;
}
#endif
