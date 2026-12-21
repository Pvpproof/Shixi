// Compile this translation unit by itself. All HTTP and launch calls are fakes.
// Optional arguments: local .NET and WebView2 files for read-only offline checks.
#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
#include <windows.h>
#include <stdio.h>
#include <winhttp.h>
#include <wincrypt.h>
#include <wintrust.h>
#include <shellapi.h>
#include <strsafe.h>

static unsigned checks;
#define CHECK(x) do { ++checks; if (!(x)) { fprintf(stderr, "FAIL %d: %s\n", __LINE__, #x); ExitProcess(1); } } while (0)

static DWORD net64, net32, requests, length, actual, sent, headers, launches;
static LPCWSTR machine, user, redirect;
static HANDLE cancel;
static BOOL verifySamples, cancelDownload, cancelTrust;
static int progress;

static LONG registry(HKEY root, LPCWSTR key, LPCWSTR name, DWORD flags, void *out, DWORD *size) {
    if (!wcscmp(name, L"Release")) {
        CHECK(root == HKEY_LOCAL_MACHINE && (flags & RRF_RT_REG_DWORD));
        CHECK(!wcscmp(key, L"SOFTWARE\\Microsoft\\NET Framework Setup\\NDP\\v4\\Full"));
        DWORD release = (flags & RRF_SUBKEY_WOW6464KEY) ? net64 : net32;
        *(DWORD *)out = release;
        return release ? ERROR_SUCCESS : ERROR_FILE_NOT_FOUND;
    }
    CHECK(!wcscmp(name, L"pv") && (flags & RRF_RT_REG_SZ));
    CHECK(!wcscmp(key, L"SOFTWARE\\Microsoft\\EdgeUpdate\\Clients\\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}"));
    CHECK(root == HKEY_LOCAL_MACHINE ? (flags & RRF_SUBKEY_WOW6432KEY) : (root == HKEY_CURRENT_USER));
    LPCWSTR version = root == HKEY_LOCAL_MACHINE ? machine : user;
    if (!version) return ERROR_FILE_NOT_FOUND;
    if (FAILED(StringCbCopyW(out, *size, version))) return ERROR_MORE_DATA;
    *size = (DWORD)(wcslen(version) + 1) * sizeof(WCHAR);
    return ERROR_SUCCESS;
}

static BOOL query(DWORD field, void *out, DWORD *size) {
    if (field == WINHTTP_QUERY_LOCATION) {
        CHECK(SUCCEEDED(StringCbCopyW(out, *size, redirect)));
        *size = (DWORD)wcslen(redirect) * sizeof(WCHAR);
    } else if (field == (WINHTTP_QUERY_STATUS_CODE | WINHTTP_QUERY_FLAG_NUMBER)) {
        *(DWORD *)out = redirect ? 302 : 200;
        ++headers;
    } else {
        CHECK(field == (WINHTTP_QUERY_CONTENT_LENGTH | WINHTTP_QUERY_FLAG_NUMBER));
        sent = 0;
        if (!length) { SetLastError(ERROR_WINHTTP_HEADER_NOT_FOUND); return FALSE; }
        *(DWORD *)out = length;
    }
    return TRUE;
}

static BOOL readData(void *out, DWORD size, DWORD *received) {
    *received = min(size, actual - sent);
    ZeroMemory(out, *received);
    sent += *received;
    if (cancelDownload) SetEvent(cancel);
    return TRUE;
}

static LONG offlineTrust(HWND hwnd, GUID *action, WINTRUST_DATA *trust) {
    if (cancelTrust) SetEvent(cancel);
    if (!verifySamples) return TRUST_E_NOSIGNATURE;
    trust->dwProvFlags |= WTD_CACHE_ONLY_URL_RETRIEVAL;
    LONG code = WinVerifyTrust(hwnd, action, trust);
    if (code && trust->dwStateAction == WTD_STATEACTION_VERIFY)
        fprintf(stderr, "Offline WinVerifyTrust status 0x%08lx\n", (DWORD)code);
    return code;
}

static BOOL blockedLaunch(void) {
    ++launches;
    SetLastError(ERROR_CANCELLED);
    return FALSE;
}

#define RegGetValueW(h,k,n,f,t,o,s) registry(h,k,n,f,o,s)
#define WinHttpOpen(...) ((void)++requests, (HINTERNET)1)
#define WinHttpSetTimeouts(...) TRUE
#define WinHttpConnect(s,h,p,f) ((void)(h), (HINTERNET)2)
#define WinHttpOpenRequest(c,m,p,v,r,a,f) ((void)(p), (HINTERNET)3)
#define WinHttpSetOption(r,o,p,n) ((*(DWORD *)(p) & WINHTTP_DISABLE_REDIRECTS) != 0)
#define WinHttpSendRequest(...) TRUE
#define WinHttpReceiveResponse(...) TRUE
#define WinHttpQueryHeaders(r,f,n,b,s,i) ((void)(r), query(f,b,s))
#define WinHttpReadData(r,b,n,c) readData(b,n,c)
#define WinHttpCloseHandle(h) ((void)(h))
#define WinVerifyTrust offlineTrust
#define ShellExecuteExW(s) ((void)(s),blockedLaunch())
#define CreateProcessW(p,c,x,y,z,f,e,d,s,i) ((void)(s),(void)(i),blockedLaunch())
#include "../installer/Prerequisites.c"

static void report(LPCWSTR message, int percent) {
    CHECK(message && *message && percent >= -1 && percent <= 100);
    if (percent >= 0) progress = percent;
}

static void sample(LPCWSTR path, const Component *app) {
    HANDLE file = CreateFileW(path, GENERIC_READ, FILE_SHARE_READ, NULL, OPEN_EXISTING, FILE_FLAG_OPEN_REPARSE_POINT, NULL);
    CHECK(file != INVALID_HANDLE_VALUE);
    verifySamples = TRUE;
    CHECK(trustedMicrosoftFile(path, file));
    CHECK(expectedProduct(path, app));
    CHECK(!expectedProduct(path, app == &net ? &web : &net));
    verifySamples = FALSE;
    CloseHandle(file);
}

int main(void) {
    cancel = CreateEventW(NULL, TRUE, FALSE, NULL);
    CHECK(cancel);
    CHECK(SxMissing() == (SX_NET | SX_WEB));
    net32 = 528039; user = L"0.0.0.0";
    CHECK(SxMissing() == (SX_NET | SX_WEB));
    net32 = 528040; user = L"1.2.3";
    CHECK(SxMissing() == SX_WEB);
    user = L"1.2.3.4";
    CHECK(!SxMissing());
    net32 = 0; net64 = 533320; user = NULL; machine = L"127.0.2651.98";
    CHECK(!SxMissing());
    CHECK(!SxInstall(SX_NET, L"unused", cancel, report) && requests == 0);
    CHECK(SxInstall(SX_WEB | SX_NET, L"unused", cancel, report) == ERROR_INVALID_PARAMETER);
    CHECK(installResult(SX_NET, 0, cancel) == 0);
    CHECK(installResult(SX_NET, 3010, cancel) == ERROR_SUCCESS_REBOOT_REQUIRED);
    CHECK(installResult(SX_NET, 1641, cancel) == ERROR_SUCCESS_REBOOT_REQUIRED);
    CHECK(installResult(SX_NET, 1602, cancel) == ERROR_CANCELLED);
    net64 = 0; machine = L"1.2.3.4b";
    CHECK(SxMissing() == (SX_NET | SX_WEB));
    CHECK(installResult(SX_NET, 5100, cancel) == 5100);
    SetEvent(cancel);
    CHECK(SxInstall(SX_NET, L"unused", cancel, report) == ERROR_CANCELLED && requests == 0);
    CHECK(installResult(SX_NET, 0, cancel) == ERROR_CANCELLED);
    CHECK(installResult(SX_NET, 3010, cancel) == ERROR_SUCCESS_REBOOT_REQUIRED);
    ResetEvent(cancel);

    WCHAR host[256];
    LPCWSTR path;
    CHECK(microsoftUrl(net.url, host, ARRAYSIZE(host), &path) && !wcscmp(path, L"/fwlink/?LinkId=2085155"));
    CHECK(microsoftUrl(web.url, host, ARRAYSIZE(host), &path) && !wcscmp(path, L"/fwlink/p/?LinkId=2124703"));
    CHECK(microsoftUrl(L"https://download.visualstudio.microsoft.com/package/a", host, ARRAYSIZE(host), &path));
    CHECK(microsoftUrl(L"https://msedge.sf.dl.delivery.mp.microsoft.com/file?a=b", host, ARRAYSIZE(host), &path));
    CHECK(!microsoftUrl(L"http://go.microsoft.com/x", host, ARRAYSIZE(host), &path));
    CHECK(!microsoftUrl(L"https://notmicrosoft.com/x", host, ARRAYSIZE(host), &path));
    CHECK(!microsoftUrl(L"https://go.microsoft.com.example.org/x", host, ARRAYSIZE(host), &path));
    CHECK(!microsoftUrl(L"https://user@go.microsoft.com/x", host, ARRAYSIZE(host), &path));

    WCHAR tmp[MAX_PATH], dir[MAX_PATH], file[MAX_PATH];
    DWORD n = GetTempPathW(ARRAYSIZE(tmp), tmp);
    CHECK(n && n < ARRAYSIZE(tmp));
    CHECK(SUCCEEDED(StringCchPrintfW(dir, ARRAYSIZE(dir), L"%sShixiTest%lu-%llu", tmp,
        GetCurrentProcessId(), (unsigned long long)GetTickCount64())));
    CHECK(CreateDirectoryW(dir, NULL));
    CHECK(SUCCEEDED(StringCchPrintfW(file, ARRAYSIZE(file), L"%s\\%s", dir, net.file)));
    HANDLE prior = CreateFileW(file, GENERIC_WRITE, 0, NULL, CREATE_NEW, FILE_ATTRIBUTE_NORMAL, NULL);
    CHECK(prior != INVALID_HANDLE_VALUE);
    CloseHandle(prior);
    CHECK(SxInstall(SX_NET, dir, cancel, report) == ERROR_FILE_EXISTS && requests == 0);
    CHECK(DeleteFileW(file));
    redirect = L"https://example.org/";
    CHECK(SxInstall(SX_NET, dir, cancel, report) == ERROR_WINHTTP_REDIRECT_FAILED && headers == 1);
    redirect = L"https://go.microsoft.com/loop";
    CHECK(SxInstall(SX_NET, dir, cancel, report) == ERROR_WINHTTP_REDIRECT_FAILED && headers == 7);
    redirect = NULL;
    length = MAX_DOWNLOAD + 1;
    CHECK(SxInstall(SX_NET, dir, cancel, report) == ERROR_BAD_LENGTH);
    length = 32; actual = 64;
    CHECK(SxInstall(SX_NET, dir, cancel, report) == ERROR_BAD_LENGTH);
    length = 512; actual = 256;
    DWORD before = requests;
    CHECK(SxInstall(SX_NET, dir, cancel, report) == ERROR_HANDLE_EOF && requests == before + 2);
    length = 102400; actual = length; cancelDownload = TRUE;
    CHECK(SxInstall(SX_NET, dir, cancel, report) == ERROR_CANCELLED && progress > 0 && progress < 100);
    cancelDownload = FALSE;
    ResetEvent(cancel);
    CHECK(SxInstall(SX_NET, dir, cancel, report) == ERROR_INVALID_IMAGE_HASH && progress == 100);
    cancelTrust = TRUE;
    CHECK(SxInstall(SX_WEB, dir, cancel, report) == ERROR_CANCELLED);
    ResetEvent(cancel);
    cancelTrust = FALSE;
    progress = -1; length = 0; actual = 4096;
    CHECK(SxInstall(SX_WEB, dir, cancel, report) == ERROR_INVALID_IMAGE_HASH && progress == -1);
    CHECK(RemoveDirectoryW(dir));
    CHECK(launches == 0);

    int argc;
    LPWSTR *argv = CommandLineToArgvW(GetCommandLineW(), &argc);
    CHECK(argv && (argc == 1 || argc == 3));
    if (argc == 3) { sample(argv[1], &net); sample(argv[2], &web); }
    LocalFree(argv);
    CloseHandle(cancel);
    printf("PASS %u prerequisite checks (%s)\n", checks, argc == 3 ? "including offline signatures" : "synthetic");
    return 0;
}
