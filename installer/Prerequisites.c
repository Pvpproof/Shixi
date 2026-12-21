// Native bootstrap only. No network or writes on the detection path.
#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
#include "Prerequisites.h"
#include <objbase.h>
#include <shellapi.h>
#include <strsafe.h>
#include <wincrypt.h>
#include <wintrust.h>
#include <softpub.h>
#include <winhttp.h>

typedef void (*Progress)(LPCWSTR, int);
typedef struct {
    LPCWSTR url, file, args, downloading, installing;
} Component;

// https://dotnet.microsoft.com/download/dotnet-framework/thank-you/net48-web-installer
// https://learn.microsoft.com/microsoft-edge/webview2/concepts/distribution
static const Component net = {
    L"https://go.microsoft.com/fwlink/?LinkId=2085155", L"ndp48-web.exe",
    L"/q /norestart /ChainingPackage Shixi",
    L"正在从微软下载 .NET Framework 4.8 引导程序…",
    L"正在安装 .NET Framework 4.8，请留意 Windows 权限提示。"
};
static const Component web = {
    L"https://go.microsoft.com/fwlink/p/?LinkId=2124703", L"MicrosoftEdgeWebview2Setup.exe",
    L"/silent /install",
    L"正在从微软下载 WebView2 引导程序…",
    L"正在安装 Microsoft Edge WebView2 运行时…"
};

static BOOL hasFramework(DWORD view) {
    DWORD release = 0, size = sizeof(release);
    return RegGetValueW(HKEY_LOCAL_MACHINE,
        L"SOFTWARE\\Microsoft\\NET Framework Setup\\NDP\\v4\\Full",
        L"Release", RRF_RT_REG_DWORD | view, NULL, &release, &size) == ERROR_SUCCESS &&
        size == sizeof(release) && release >= 528040;
}

static BOOL hasWebView(HKEY root, DWORD view) {
    WCHAR value[64];
    DWORD size = sizeof(value);
    if (RegGetValueW(root, L"SOFTWARE\\Microsoft\\EdgeUpdate\\Clients\\"
        L"{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}", L"pv",
        RRF_RT_REG_SZ | RRF_NOEXPAND | view, NULL, value, &size) != ERROR_SUCCESS ||
        size != (wcslen(value) + 1) * sizeof(WCHAR)) return FALSE;

    // Evergreen registers a four-part version. Ignore the 0.0.0.0 placeholder.
    BOOL nonzero = FALSE;
    LPCWSTR p = value;
    for (int part = 0; part < 4; ++part) {
        if (part && *p++ != L'.') return FALSE;
        if (*p < L'0' || *p > L'9') return FALSE;
        while (*p >= L'0' && *p <= L'9') {
            if (*p != L'0') nonzero = TRUE;
            ++p;
        }
    }
    return !*p && nonzero;
}

DWORD SxMissing(void) {
    DWORD bits = 0;
    if (!hasFramework(RRF_SUBKEY_WOW6464KEY) && !hasFramework(RRF_SUBKEY_WOW6432KEY))
        bits |= SX_NET;
    if (!hasWebView(HKEY_LOCAL_MACHINE, RRF_SUBKEY_WOW6432KEY) && !hasWebView(HKEY_CURRENT_USER, 0))
        bits |= SX_WEB;
    return bits;
}

static BOOL cancelled(HANDLE event) {
    return WaitForSingleObject(event, 0) != WAIT_TIMEOUT;
}

// The two web installers are small. Limit even a chunked response, and
// distinguish an incomplete download from a completed file with a bad signature.
#define MAX_DOWNLOAD (16u * 1024u * 1024u)
static DWORD receive(HINTERNET request, HANDLE file, HANDLE cancel, Progress report,
                     LPCWSTR message, ULONGLONG deadline) {
    DWORD length = 0, total = 0, size = sizeof(length);
    if (!WinHttpQueryHeaders(request, WINHTTP_QUERY_CONTENT_LENGTH | WINHTTP_QUERY_FLAG_NUMBER,
        NULL, &length, &size, NULL)) {
        DWORD error = GetLastError();
        if (error != ERROR_WINHTTP_HEADER_NOT_FOUND) return error;
        length = 0;
    } else if (!length || length > MAX_DOWNLOAD) return ERROR_BAD_LENGTH;

    BYTE buffer[32768];
    for (;;) {
        if (cancelled(cancel)) return ERROR_CANCELLED;
        if (GetTickCount64() >= deadline) return ERROR_WINHTTP_TIMEOUT;
        DWORD count, written;
        if (!WinHttpReadData(request, buffer, sizeof(buffer), &count)) return GetLastError();
        if (!count) break;
        if (count > (length ? length : MAX_DOWNLOAD) - total) return ERROR_BAD_LENGTH;
        if (!WriteFile(file, buffer, count, &written, NULL)) return GetLastError();
        if (written != count) return ERROR_WRITE_FAULT;
        total += count;
        if (length) report(message, (int)(total * 100u / length));
    }
    return total && (!length || total == length) ? ERROR_SUCCESS : ERROR_HANDLE_EOF;
}

// Follow the FWLink ourselves. WinHTTP must never follow an unchecked redirect.
static BOOL microsoftUrl(LPCWSTR url, LPWSTR host, DWORD capacity, LPCWSTR *path) {
    static const WCHAR suffix[] = L".microsoft.com";
    if (!url || _wcsnicmp(url, L"https://", 8) || wcspbrk(url, L"\\#\r\n\t ")) return FALSE;
    LPCWSTR slash = wcschr(url + 8, L'/');
    if (!slash) return FALSE;
    size_t n = (size_t)(slash - (url + 8));
    if (n >= capacity || n < ARRAYSIZE(suffix) ||
        _wcsnicmp(slash - (ARRAYSIZE(suffix) - 1), suffix, ARRAYSIZE(suffix) - 1)) return FALSE;
    for (size_t i = 0; i < n; ++i) {
        WCHAR c = url[8 + i];
        if (c == L'.' && (!i || url[7 + i] == L'.')) return FALSE;
        if (!(c >= L'a' && c <= L'z') && !(c >= L'A' && c <= L'Z') &&
            !(c >= L'0' && c <= L'9') && c != L'.' && c != L'-') return FALSE;
    }
    if (FAILED(StringCchCopyNW(host, capacity, url + 8, n))) return FALSE;
    *path = slash;
    return TRUE;
}

static DWORD fetch(const Component *app, HANDLE file, HANDLE cancel, Progress report) {
    WCHAR url[4096], host[256];
    if (FAILED(StringCchCopyW(url, ARRAYSIZE(url), app->url))) return ERROR_INVALID_PARAMETER;
    report(app->downloading, -1);
    if (cancelled(cancel)) return ERROR_CANCELLED;
    HINTERNET connection = NULL, request = NULL;
    HINTERNET session = WinHttpOpen(L"Shixi Setup", WINHTTP_ACCESS_TYPE_AUTOMATIC_PROXY,
        WINHTTP_NO_PROXY_NAME, WINHTTP_NO_PROXY_BYPASS, 0);
    if (!session) return GetLastError();
    DWORD result = ERROR_WINHTTP_REDIRECT_FAILED;
    ULONGLONG deadline = GetTickCount64() + 90000;
    if (!WinHttpSetTimeouts(session, 8000, 10000, 10000, 12000)) { result = GetLastError(); goto done; }
    for (int hop = 0; hop <= 5; ++hop) {
        if (cancelled(cancel)) { result = ERROR_CANCELLED; break; }
        if (GetTickCount64() >= deadline) { result = ERROR_WINHTTP_TIMEOUT; break; }
        LPCWSTR path;
        if (!microsoftUrl(url, host, ARRAYSIZE(host), &path)) break;
        connection = WinHttpConnect(session, host, INTERNET_DEFAULT_HTTPS_PORT, 0);
        if (!connection) { result = GetLastError(); break; }
        request = WinHttpOpenRequest(connection, L"GET", path, NULL, WINHTTP_NO_REFERER,
            WINHTTP_DEFAULT_ACCEPT_TYPES, WINHTTP_FLAG_SECURE | WINHTTP_FLAG_REFRESH);
        DWORD disabled = WINHTTP_DISABLE_REDIRECTS | WINHTTP_DISABLE_COOKIES | WINHTTP_DISABLE_AUTHENTICATION;
        DWORD status = 0, size = sizeof(status);
        if (!request || !WinHttpSetOption(request, WINHTTP_OPTION_DISABLE_FEATURE, &disabled, sizeof(disabled)) ||
            !WinHttpSendRequest(request, NULL, 0, NULL, 0, 0, 0)) { result = GetLastError(); break; }
        if (cancelled(cancel)) { result = ERROR_CANCELLED; break; }
        if (!WinHttpReceiveResponse(request, NULL) ||
            !WinHttpQueryHeaders(request, WINHTTP_QUERY_STATUS_CODE | WINHTTP_QUERY_FLAG_NUMBER,
                NULL, &status, &size, NULL)) { result = GetLastError(); break; }
        if (status == 200) {
            result = receive(request, file, cancel, report, app->downloading, deadline);
            break;
        }
        if (status != 301 && status != 302 && status != 303 && status != 307 && status != 308) {
            result = (status >= 500 && status <= 504) ? ERROR_RETRY : ERROR_WINHTTP_INVALID_SERVER_RESPONSE;
            break;
        }
        size = sizeof(url);
        if (!WinHttpQueryHeaders(request, WINHTTP_QUERY_LOCATION, NULL, url, &size, NULL) ||
            size != wcslen(url) * sizeof(WCHAR)) break;
        WinHttpCloseHandle(request); request = NULL;
        WinHttpCloseHandle(connection); connection = NULL;
    }
done:
    if (request) WinHttpCloseHandle(request);
    if (connection) WinHttpCloseHandle(connection);
    WinHttpCloseHandle(session);
    return cancelled(cancel) ? ERROR_CANCELLED : result;
}

// Inspect the actual file signer selected by Windows, not a countersigner,
// a display name, or a second unrelated certificate carried by the file.
static BOOL microsoftSubject(PCCERT_CONTEXT cert, LPCSTR oid) {
    static const WCHAR name[] = L"Microsoft Corporation";
    WCHAR value[128];
    return CertGetNameStringW(cert, CERT_NAME_ATTR_TYPE, 0, (void *)oid, value,
        ARRAYSIZE(value)) == ARRAYSIZE(name) && !wcscmp(value, name);
}

static BOOL microsoftRoot(PCCERT_CHAIN_CONTEXT chain, DWORD flags) {
    CERT_CHAIN_POLICY_PARA parameters = {0};
    CERT_CHAIN_POLICY_STATUS status = {0};
    parameters.cbSize = sizeof(parameters);
    parameters.dwFlags = flags;
    status.cbSize = sizeof(status);
    return chain && CertVerifyCertificateChainPolicy(CERT_CHAIN_POLICY_MICROSOFT_ROOT,
        chain, &parameters, &status) && !status.dwError;
}

static BOOL trustedMicrosoftFile(LPCWSTR path, HANDLE file) {
    GUID action = WINTRUST_ACTION_GENERIC_VERIFY_V2;
    WINTRUST_FILE_INFO info = {0};
    WINTRUST_DATA trust = {0};
    info.cbStruct = sizeof(info);
    info.pcwszFilePath = path;
    info.hFile = file;
    trust.cbStruct = sizeof(trust);
    trust.dwUIChoice = WTD_UI_NONE;
    trust.fdwRevocationChecks = WTD_REVOKE_WHOLECHAIN;
    trust.dwProvFlags = WTD_REVOCATION_CHECK_CHAIN_EXCLUDE_ROOT;
    trust.dwUnionChoice = WTD_CHOICE_FILE;
    trust.pFile = &info;
    trust.dwStateAction = WTD_STATEACTION_VERIFY;
    BOOL valid = FALSE;
    if (WinVerifyTrust(INVALID_HANDLE_VALUE, &action, &trust) == ERROR_SUCCESS && trust.hWVTStateData) {
        CRYPT_PROVIDER_DATA *provider = WTHelperProvDataFromStateData(trust.hWVTStateData);
        CRYPT_PROVIDER_SGNR *signer = provider ? WTHelperGetProvSignerFromChain(provider, 0, FALSE, 0) : NULL;
        CRYPT_PROVIDER_CERT *leaf = signer ? WTHelperGetProvCertFromChain(signer, 0) : NULL;
        valid = leaf && leaf->pCert &&
            microsoftSubject(leaf->pCert, szOID_COMMON_NAME) &&
            microsoftSubject(leaf->pCert, szOID_ORGANIZATION_NAME) &&
            (microsoftRoot(signer->pChainContext, 0) || microsoftRoot(signer->pChainContext,
                MICROSOFT_ROOT_CERT_CHAIN_POLICY_CHECK_APPLICATION_ROOT_FLAG));
    }
    trust.dwStateAction = WTD_STATEACTION_CLOSE;
    WinVerifyTrust(INVALID_HANDLE_VALUE, &action, &trust);
    return valid;
}

static BOOL matchesField(void *data, const WORD *translation, LPCWSTR key, LPCWSTR expected) {
    WCHAR query[96];
    void *text;
    UINT count;
    return SUCCEEDED(StringCchPrintfW(query, ARRAYSIZE(query),
        L"\\StringFileInfo\\%04x%04x\\%s", (unsigned)translation[0], (unsigned)translation[1], key)) &&
        VerQueryValueW(data, query, &text, &count) && count == wcslen(expected) + 1 &&
        !_wcsicmp((LPCWSTR)text, expected);
}

static BOOL expectedProduct(LPCWSTR path, const Component *app) {
    DWORD ignored, size = GetFileVersionInfoSizeExW(FILE_VER_GET_NEUTRAL, path, &ignored);
    if (!size || size > MAX_DOWNLOAD) return FALSE;
    void *data = HeapAlloc(GetProcessHeap(), 0, size), *lang;
    UINT bytes;
    if (!data) return FALSE;
    BOOL valid = GetFileVersionInfoExW(FILE_VER_GET_NEUTRAL, path, 0, size, data) &&
        VerQueryValueW(data, L"\\VarFileInfo\\Translation", &lang, &bytes) && bytes >= 2 * sizeof(WORD) &&
        matchesField(data, lang, L"ProductName", app == &net ? L"Microsoft .NET Framework 4.8" : L"Microsoft Edge Update") &&
        matchesField(data, lang, L"OriginalFilename", app == &net ? net.file : L"MicrosoftEdgeUpdateSetup.exe");
    HeapFree(GetProcessHeap(), 0, data);
    return valid;
}

static DWORD startInstaller(const Component *app, LPCWSTR path, LPCWSTR folder, HANDLE *process) {
    if (app == &web) {
        WCHAR command[MAX_PATH + 64];
        if (FAILED(StringCchPrintfW(command, ARRAYSIZE(command), L"\"%s\" %s", path, app->args)))
            return ERROR_FILENAME_EXCED_RANGE;
        STARTUPINFOW startup = {0};
        PROCESS_INFORMATION child = {0};
        startup.cb = sizeof(startup);
        if (!CreateProcessW(path, command, NULL, NULL, FALSE, CREATE_NO_WINDOW, NULL,
            folder, &startup, &child)) return GetLastError();
        CloseHandle(child.hThread);
        *process = child.hProcess;
        return ERROR_SUCCESS;
    }

    // Only the machine-wide Framework setup requests elevation.
    HRESULT hr = CoInitializeEx(NULL, COINIT_APARTMENTTHREADED | COINIT_DISABLE_OLE1DDE);
    if (FAILED(hr)) return ERROR_INSTALL_FAILURE;
    SHELLEXECUTEINFOW setup = {0};
    setup.cbSize = sizeof(setup);
    setup.fMask = SEE_MASK_NOCLOSEPROCESS | SEE_MASK_NOASYNC | SEE_MASK_FLAG_NO_UI;
    setup.lpVerb = L"runas";
    setup.lpFile = path;
    setup.lpParameters = app->args;
    setup.lpDirectory = folder;
    setup.nShow = SW_SHOWNORMAL;
    DWORD code = ShellExecuteExW(&setup) ? ERROR_SUCCESS : GetLastError();
    *process = setup.hProcess;
    CoUninitialize();
    return code;
}

static DWORD installResult(DWORD bit, DWORD code, HANDLE cancel) {
    if (HRESULT_FACILITY(code) == FACILITY_WIN32) code = HRESULT_CODE(code);
    if (code == ERROR_SUCCESS_REBOOT_REQUIRED || code == ERROR_SUCCESS_REBOOT_INITIATED)
        return ERROR_SUCCESS_REBOOT_REQUIRED;
    if (cancelled(cancel) || code == ERROR_INSTALL_USEREXIT || code == ERROR_CANCELLED)
        return ERROR_CANCELLED;

    // An overlapping Windows or Edge update may finish while our setup runs.
    for (int i = 0; i < 20; ++i) {
        if (!(SxMissing() & bit)) return ERROR_SUCCESS;
        if (code != ERROR_SUCCESS) return code;
        if (WaitForSingleObject(cancel, 150) != WAIT_TIMEOUT) return ERROR_CANCELLED;
    }
    return (SxMissing() & bit) ? ERROR_INSTALL_FAILURE : ERROR_SUCCESS;
}

static DWORD installLocked(DWORD bit, const Component *app, LPCWSTR path, LPCWSTR folder,
                           HANDLE file, HANDLE cancel, Progress report) {
    BY_HANDLE_FILE_INFORMATION info;
    if (!GetFileInformationByHandle(file, &info)) return GetLastError();
    if (info.nNumberOfLinks != 1 || (info.dwFileAttributes & FILE_ATTRIBUTE_REPARSE_POINT) ||
        info.nFileSizeHigh || info.nFileSizeLow > MAX_DOWNLOAD) return ERROR_INVALID_DATA;
    if (cancelled(cancel)) return ERROR_CANCELLED;
    report(L"正在验证微软数字签名…", -1);
    if (cancelled(cancel)) return ERROR_CANCELLED;
    BOOL trusted = trustedMicrosoftFile(path, file);
    if (cancelled(cancel)) return ERROR_CANCELLED;
    if (!trusted) return ERROR_INVALID_IMAGE_HASH;
    if (!expectedProduct(path, app)) return ERROR_BAD_EXE_FORMAT;
    if (cancelled(cancel)) return ERROR_CANCELLED;
    if (!(SxMissing() & bit)) return ERROR_SUCCESS;

    report(app->installing, -1);
    if (cancelled(cancel)) return ERROR_CANCELLED;
    HANDLE process = NULL;
    DWORD code = startInstaller(app, path, folder, &process);
    if (code) return code;
    if (!process) return ERROR_INSTALL_FAILURE;
    if (WaitForSingleObject(process, INFINITE) != WAIT_OBJECT_0 || !GetExitCodeProcess(process, &code))
        code = ERROR_INSTALL_FAILURE;
    CloseHandle(process);
    return installResult(bit, code, cancel);
}

static BOOL transient(DWORD code) {
    return code == ERROR_WINHTTP_TIMEOUT || code == ERROR_WINHTTP_CANNOT_CONNECT ||
        code == ERROR_WINHTTP_CONNECTION_ERROR || code == ERROR_WINHTTP_NAME_NOT_RESOLVED ||
        code == ERROR_HANDLE_EOF || code == ERROR_RETRY;
}

DWORD SxInstall(DWORD bit, LPCWSTR folder, HANDLE cancel, Progress report) {
    if ((bit != SX_NET && bit != SX_WEB) || !folder || !*folder || !cancel || !report)
        return ERROR_INVALID_PARAMETER;
    if (cancelled(cancel)) return ERROR_CANCELLED;
    if (!(SxMissing() & bit)) return ERROR_SUCCESS;

    const Component *app = bit == SX_NET ? &net : &web;
    WCHAR path[MAX_PATH];
    if (FAILED(StringCchPrintfW(path, ARRAYSIZE(path), L"%s\\%s", folder, app->file)))
        return ERROR_FILENAME_EXCED_RANGE;
    // Keep the private folder in place and never overwrite a pre-existing file.
    HANDLE dir = CreateFileW(folder, FILE_READ_ATTRIBUTES, FILE_SHARE_READ | FILE_SHARE_WRITE,
        NULL, OPEN_EXISTING, FILE_FLAG_BACKUP_SEMANTICS | FILE_FLAG_OPEN_REPARSE_POINT, NULL);
    if (dir == INVALID_HANDLE_VALUE) return GetLastError();
    BY_HANDLE_FILE_INFORMATION info;
    DWORD code = ERROR_DIRECTORY;
    if (!GetFileInformationByHandle(dir, &info) || !(info.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) ||
        (info.dwFileAttributes & FILE_ATTRIBUTE_REPARSE_POINT)) goto done;
    HANDLE output = CreateFileW(path, GENERIC_WRITE, 0, NULL, CREATE_NEW,
        FILE_ATTRIBUTE_NORMAL | FILE_FLAG_OPEN_REPARSE_POINT, NULL);
    if (output == INVALID_HANDLE_VALUE) { code = GetLastError(); goto done; }
    BOOL alreadyInstalled = FALSE;
    code = fetch(app, output, cancel, report);
    if (transient(code)) {
        report(L"下载中断，正在重试…", -1);
        LARGE_INTEGER start = {0};
        if (WaitForSingleObject(cancel, 750) != WAIT_TIMEOUT) code = ERROR_CANCELLED;
        else if (!(SxMissing() & bit)) { alreadyInstalled = TRUE; code = ERROR_SUCCESS; }
        else if (!SetFilePointerEx(output, start, NULL, FILE_BEGIN) || !SetEndOfFile(output)) code = GetLastError();
        else code = fetch(app, output, cancel, report);
    }
    CloseHandle(output);
    if (code == ERROR_SUCCESS && !alreadyInstalled) {
        // Deny writes and deletion from verification through process exit.
        HANDLE input = CreateFileW(path, GENERIC_READ, FILE_SHARE_READ, NULL, OPEN_EXISTING,
            FILE_FLAG_OPEN_REPARSE_POINT, NULL);
        if (input == INVALID_HANDLE_VALUE) code = GetLastError();
        else {
            code = installLocked(bit, app, path, folder, input, cancel, report);
            CloseHandle(input);
        }
    }
    DeleteFileW(path);
done:
    CloseHandle(dir);
    if (code != ERROR_SUCCESS_REBOOT_REQUIRED && cancelled(cancel)) return ERROR_CANCELLED;
    return code;
}
