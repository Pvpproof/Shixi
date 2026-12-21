// Shared by the native entry point and the offline test double.
// Only components disclosed in the initial dialog may be installed.
#ifndef SHIXI_BOOTSTRAP_LOGIC
#define SHIXI_BOOTSTRAP_LOGIC
#include "Prerequisites.h"

static DWORD PrepareRuntimes(DWORD disclosed, LPCWSTR folder, HANDLE cancel, void (*report)(LPCWSTR, int)) {
    const DWORD order[] = {SX_NET, SX_WEB};
    if (disclosed & ~(SX_NET | SX_WEB)) return ERROR_INVALID_PARAMETER;
    for (unsigned i = 0; i < ARRAYSIZE(order); ++i) {
        if (WaitForSingleObject(cancel, 0) != WAIT_TIMEOUT) return ERROR_CANCELLED;
        DWORD missing = SxMissing();
        if (missing & ~disclosed) return ERROR_RETRY;
        if (!(missing & order[i])) continue;
        DWORD code = SxInstall(order[i], folder, cancel, report);
        if (code != ERROR_SUCCESS) return code;
        if (SxMissing() & order[i]) return ERROR_INSTALL_FAILURE;
    }
    if (WaitForSingleObject(cancel, 0) != WAIT_TIMEOUT) return ERROR_CANCELLED;
    return SxMissing() == 0 ? ERROR_SUCCESS : ERROR_INSTALL_FAILURE;
}
#endif
