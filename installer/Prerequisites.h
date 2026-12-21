#ifndef SHIXI_PREREQUISITES_H
#define SHIXI_PREREQUISITES_H

#include <windows.h>

#define SX_NET 1u
#define SX_WEB 2u

/* Read-only. A set bit means the corresponding runtime is missing. */
DWORD SxMissing(void);

/* Worker thread, one disclosed component at a time. The caller owns a fresh
   private directory (no trailing slash) and a manual-reset cancellation event.
   Progress is -1 for indeterminate work, otherwise 0..100 for the download.
   After handing off to Microsoft, never kill an in-progress servicing job.
   Return ERROR_SUCCESS, ERROR_SUCCESS_REBOOT_REQUIRED, ERROR_CANCELLED or a
   Windows error. Recheck SxMissing before starting the managed application. */
DWORD SxInstall(DWORD bit, LPCWSTR folder, HANDLE cancel, void (*report)(LPCWSTR, int));

#endif
