// Deterministic runtime matrix; no real registry changes, installs or requests.
#include <windows.h>
#include <stdio.h>
#include "../installer/BootstrapLogic.h"

static DWORD missing, attempts, order, failureBit, status;
static BOOL remain, extra, cancelAfter;
static unsigned assertions;
#define CHECK(expr) do { ++assertions; if (!(expr)) {fprintf(stderr, "FAIL at %d: %s\n", __LINE__, #expr); ExitProcess(1);} } while(0)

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
    printf("PASS native prerequisite planning: %u checks, four runtime combinations, cancellation, reboot, consent and errors\n",assertions);
    return 0;
}
