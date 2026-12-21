// Deterministic runtime matrix; no real registry changes, installs or requests.
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <stdio.h>
#include "../installer/BootstrapLogic.h"

static DWORD missing, attempts, order, failureBit, status;
static BOOL remain, extra, cancelAfter;
static unsigned assertions;
#define CHECK(expr) do { ++assertions; if (!(expr)) {fprintf(stderr, "FAIL at %d: %s\n", __LINE__, #expr); ExitProcess(1);} } while(0)

// Include the actual option and hand-off logic, replacing disk and process
// access. The environment values below live in this test process only.
static DWORD mainAttr, uninstallAttr;
static BOOL expectConfirmed, refuseStart;
static LPCWSTR expectDesktop;
static unsigned invoked;

static DWORD FileAttributes(LPCWSTR name) {
    if (!wcscmp(name, L"X:\\Fixture\\Programs\\Shixi\\Shixi.exe")) return mainAttr;
    CHECK(!wcscmp(name, L"X:\\Fixture\\Programs\\Shixi\\Uninstall.exe"));
    return uninstallAttr;
}

static void CheckHint(LPCWSTR name, LPCWSTR expected) {
    WCHAR value[32];
    DWORD n = GetEnvironmentVariableW(name, value, ARRAYSIZE(value));
    if (expected) CHECK(n == wcslen(expected) && !wcscmp(value, expected));
    else CHECK(n == 0 && GetLastError() == ERROR_ENVVAR_NOT_FOUND);
}

static BOOL StartStub(LPCWSTR exe, LPCWSTR command, LPCWSTR directory,
                      STARTUPINFOW *startup, PROCESS_INFORMATION *child) {
    ++invoked;
    CHECK(!wcscmp(directory, L"X:\\Setup folder"));
    CHECK(!wcscmp(exe, L"X:\\Setup folder\\ShixiSetup.exe"));
    CHECK(!wcscmp(command, expectConfirmed ? L"\"X:\\Setup folder\\ShixiSetup.exe\" /setup-confirmed" :
        L"\"X:\\Setup folder\\ShixiSetup.exe\""));
    CHECK(startup->cb == sizeof(*startup) && child != NULL);
    CheckHint(L"SHIXI_SETUP_CONFIRMED", expectConfirmed ? L"1" : NULL);
    CheckHint(L"SHIXI_SETUP_DESKTOP", expectDesktop);
    if (refuseStart) SetLastError(ERROR_ACCESS_DENIED);
    return !refuseStart;
}

#define SX_BOOTSTRAP_TEST
#define GetFileAttributesW FileAttributes
#define CreateProcessW(e,c,a,b,i,f,v,d,s,p) StartStub(e,c,d,s,p)
#include "../installer/Bootstrap.c"

static void handoff(BOOL confirmed, BOOL update, BOOL checked, LPCWSTR value) {
    PROCESS_INFORMATION child = {0};
    expectConfirmed = confirmed;
    expectDesktop = value;
    CHECK(SetEnvironmentVariableW(L"SHIXI_SETUP_CONFIRMED", L"stale"));
    CHECK(SetEnvironmentVariableW(L"SHIXI_SETUP_DESKTOP", L"stale"));
    DWORD result = StartManaged(L"X:\\Setup folder\\ShixiSetup.exe", L"X:\\Setup folder",
        confirmed, update, checked, &child);
    CHECK(result == (refuseStart ? ERROR_ACCESS_DENIED : ERROR_SUCCESS));
    CheckHint(L"SHIXI_SETUP_CONFIRMED", NULL);
    CheckHint(L"SHIXI_SETUP_DESKTOP", NULL);
}

static void desktopChoices(void) {
    TASKDIALOGCONFIG fresh = {0}, upgrade = {0};
    fresh.dwFlags = TDF_CALLBACK_TIMER;
    DesktopOption(&fresh, FALSE);
    CHECK(fresh.pszVerificationText && !wcscmp(fresh.pszVerificationText, L"在桌面创建快捷方式"));
    CHECK((fresh.dwFlags & TDF_VERIFICATION_FLAG_CHECKED) && (fresh.dwFlags & TDF_CALLBACK_TIMER));
    DesktopOption(&upgrade, TRUE);
    CHECK(!upgrade.pszVerificationText && !(upgrade.dwFlags & TDF_VERIFICATION_FLAG_CHECKED));

    mainAttr = uninstallAttr = INVALID_FILE_ATTRIBUTES;
    CHECK(!ExistingInstall(L"X:\\Fixture"));
    mainAttr = FILE_ATTRIBUTE_NORMAL;
    CHECK(ExistingInstall(L"X:\\Fixture"));
    mainAttr = FILE_ATTRIBUTE_DIRECTORY;
    CHECK(!ExistingInstall(L"X:\\Fixture"));
    uninstallAttr = FILE_ATTRIBUTE_NORMAL;
    CHECK(ExistingInstall(L"X:\\Fixture"));

    handoff(TRUE, FALSE, TRUE, L"1");
    handoff(TRUE, FALSE, FALSE, L"0");
    handoff(FALSE, FALSE, TRUE, NULL);
    handoff(TRUE, TRUE, TRUE, NULL);
    refuseStart = TRUE;
    handoff(TRUE, FALSE, FALSE, L"0");
    CHECK(invoked == 5);
    CHECK(wcsstr(FailureAdvice(ERROR_INVALID_IMAGE_HASH), L"验证"));
    CHECK(wcsstr(FailureAdvice(ERROR_WINHTTP_TIMEOUT), L"网络"));
    CHECK(wcsstr(FailureAdvice(ERROR_DISK_FULL), L"空间"));
    CHECK(wcsstr(FailureAdvice(ERROR_ACCESS_DENIED), L"权限"));
}

DWORD SxMissing(void) {return missing;}
DWORD SxInstall(DWORD bit, LPCWSTR dir, HANDLE cancel, void (*report)(LPCWSTR,int)) {
    CHECK(bit == SX_NET || bit == SX_WEB);
    CHECK((missing & bit) != 0);
    CHECK(dir != NULL && !lstrcmpW(dir,L"test"));
    CHECK(report == NULL);
    ++attempts;
    order = order * 10 + bit;
    if (failureBit == bit) return status;
    if (!remain) missing &= ~bit;
    if (extra) missing |= SX_WEB;
    if (cancelAfter) SetEvent(cancel);
    return ERROR_SUCCESS;
}
static HANDLE stop;
static void reset(DWORD initial) {
    ResetEvent(stop);
    missing = initial;
    attempts = order = failureBit = status = 0;
    remain = extra = cancelAfter = FALSE;
}
static DWORD run(DWORD allowed) {
    return PrepareRuntimes(allowed, L"test", stop, NULL);
}
int main(void) {
    desktopChoices();
    stop = CreateEventW(NULL, TRUE, FALSE, NULL);
    CHECK(stop != NULL);
    const DWORD both = SX_NET | SX_WEB;
    reset(0);       CHECK(run(0) == 0 && !attempts);
    reset(SX_NET);  CHECK(run(SX_NET) == 0 && order == 1 && !missing);
    reset(SX_WEB);  CHECK(run(SX_WEB) == 0 && order == 2 && !missing);
    reset(both);    CHECK(run(both) == 0 && order == 12 && attempts == 2 && !missing);
    reset(SX_WEB);  CHECK(run(both) == 0 && order == 2);
    reset(SX_NET);  CHECK(run(SX_WEB) == ERROR_RETRY && !attempts);
    reset(both);    CHECK(run(8) == ERROR_INVALID_PARAMETER && !attempts);
    reset(both);    SetEvent(stop); CHECK(run(both) == ERROR_CANCELLED && !attempts);
    reset(both);    cancelAfter = TRUE; CHECK(run(both) == ERROR_CANCELLED && order == 1);
    reset(SX_NET);  extra = TRUE; CHECK(run(SX_NET) == ERROR_RETRY && order == 1);
    reset(both);    remain = TRUE; CHECK(run(both) == ERROR_INSTALL_FAILURE && order == 1);
    reset(both);    failureBit = SX_NET; status = ERROR_SUCCESS_REBOOT_REQUIRED;
    CHECK(run(both) == ERROR_SUCCESS_REBOOT_REQUIRED && order == 1);
    reset(both);    failureBit = SX_NET; status = ERROR_ACCESS_DENIED;
    CHECK(run(both) == ERROR_ACCESS_DENIED && order == 1);
    reset(both);    failureBit = SX_WEB; status = ERROR_INSTALL_USEREXIT;
    CHECK(run(both) == ERROR_INSTALL_USEREXIT && order == 12);
    reset(both);    failureBit = SX_WEB; status = ERROR_INVALID_DATA;
    CHECK(run(both) == ERROR_INVALID_DATA && order == 12);
    CloseHandle(stop);
    printf("PASS native setup: %u checks, prerequisite planning, desktop choice, one-time consent, cancellation and errors\n",assertions);
    return 0;
}
