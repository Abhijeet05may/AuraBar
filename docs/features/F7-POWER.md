# F7 — Power tab

## Actions
| Action | API | Notes |
|---|---|---|
| Lock | `LockWorkStation()` | instant, no hold needed |
| Sleep | `SetSuspendState(false, false, false)` (powrprof.dll) | If hibernate is enabled & hybrid sleep, Windows decides; fine |
| Hibernate | `SetSuspendState(true, false, false)` | Hide card if `IsPwrHibernateAllowed()` is false |
| Log off | `ExitWindowsEx(EWX_LOGOFF, SHTDN_REASON_FLAG_PLANNED)` | |
| Restart | `ExitWindowsEx(EWX_REBOOT, …)` | needs `SE_SHUTDOWN_NAME` privilege → `AdjustTokenPrivileges` |
| Shut down | `ExitWindowsEx(EWX_POWEROFF, …)` | same privilege; alternative `InitiateShutdownW` |

Optionally respect Fast Startup by using `shutdown /s /hybrid /t 0` for shut down (setting).

## Safety (mandatory)
- All except Lock use **HoldToConfirmButton** (1 s hold, ring fills, release cancels; keyboard: hold Space/Enter).
- Before Log off/Restart/Shut down: hide the panel, wait 200 ms, then act.
- Nice-to-have **Timer**: "Shut down in 15/30/60/custom min" → `shutdown /s /t N`; show countdown chip
  in pill; Cancel → `shutdown /a`.

## Acceptance
- No action triggers on a single click.
- Works without admin rights for a standard user.
