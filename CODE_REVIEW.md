# KeepAwake Code Review

Date: 2026-12-07  
Branch: `power-management` (`bbe8988`) plus current uncommitted working-tree changes  
Scope: full working tree, with emphasis on the power-management, scheduling, keyboard-input, tray-icon, and new logging implementation.

## Verification performed

| Check | Result |
| --- | --- |
| `dotnet build KeepAwake.sln -c Release -v:minimal` | PASS, 0 warnings / 0 errors |
| `powershell.exe -NoProfile -ExecutionPolicy Bypass -File ./KeepAwake.Tests.ps1 -Configuration Release` | FAIL: `BadImageFormatException` when 64-bit PowerShell loads the x86 assembly |
| `C:\Windows\SysWOW64\WindowsPowerShell\v1.0\powershell.exe -NoProfile -ExecutionPolicy Bypass -File ./KeepAwake.Tests.ps1 -Configuration Release` | PASS: 188 regression checks |
| `dotnet list KSaver/KeepAwake.csproj package --vulnerable --include-transitive` | No vulnerable packages reported |

## Summary

No critical or high-severity defects were found. The scheduler/power state machine is substantial and already has unusually broad regression coverage. The main remaining risks are silent misconfiguration, diagnostics that can be ineffective in common deployments, and a test harness that does not run under the default PowerShell on 64-bit Windows.

| Severity | Count |
| --- | ---: |
| Medium | 4 |
| Low | 4 |

## Findings for later implementation

### M-01 — Silent no-op configurations are accepted

**Severity:** Medium  
**Area:** configuration validation / user-visible correctness

**Evidence:**

- `KSaver/KeepAwakeMainForm.cs:457-473` validates numeric ranges, boolean flags, and equal schedule endpoints, but does not reject configurations where no keep-awake mechanism is active.
- With `KeyboardInputMethod.None`, `Fire` returns without doing anything at `KSaver/KeepAwakeMainForm.cs:695-699`, and the heartbeat timer is disabled at `KSaver/KeepAwakeMainForm.cs:780`.
- Windows power management is requested only when `usePowerManagement` is true at `KSaver/KeepAwakeMainForm.cs:795`.
- `IsActivelyKeepingAwake` at `KSaver/KeepAwakeMainForm.cs:848-861` only considers enabled/schedule state. It does not consider whether any actual keep-awake mechanism is configured. The tray can therefore show the active color icon at `KSaver/KeepAwakeMainForm.cs:868-886` while the application performs no keep-awake action.
- Similarly, `UseSchedule` can be enabled while all four schedule windows are disabled or all days are inactive. `ValidateSettings` does not reject or warn about that permanently inactive configuration.

**Impact:**

A user can accidentally apply `Keyboard input = None` with `Use Windows power management` unchecked, or enable scheduling with no enabled windows/days. KeepAwake then appears enabled but provides no protection. The tooltip mentions the `None` interaction, but a tooltip is easy to miss and does not prevent the silent no-op state.

**Recommended implementation:**

1. During `UpdateValues`/configuration apply, detect `keyboardMethod == KeyboardInputMethod.None && !powerManagementEnabled` and either reject it or require explicit confirmation.
2. When `useSchedule == 1`, detect when no schedule window is enabled or no day is active and reject or prominently warn.
3. If these configurations must remain supported, distinguish them visually in the tray icon/text instead of showing the normal active state.
4. Add regression tests for both combinations.

---

### M-02 — Startup power-request failures never produce the intended balloon notification

**Severity:** Medium  
**Area:** power-management error reporting

**Evidence:**

- The constructor calls `Initialize()` at `KSaver/KeepAwakeMainForm.cs:224`, before the form is shown.
- `startupShown` is not set until `OnShown` at `KSaver/KeepAwakeMainForm.cs:487-491`.
- On a power-request failure, the notification is gated by `startupShown && powerRetryAttempt == 1` at `KSaver/KeepAwakeMainForm.cs:818-827`.

**Problem:**

When a previously saved power-management configuration causes the first `SetThreadExecutionState` call during startup to fail:

1. The failure happens before `startupShown` is true, so the balloon is suppressed.
2. That same failure increments `powerRetryAttempt` to 1.
3. On later retries, `startupShown` may be true, but the next failure increments the attempt from 1 to 2, so `powerRetryAttempt == 1` is never true again.

As a result, the normal persistent-startup-failure path never shows the warning balloon.

**Impact:**

If Windows rejects the power request, the user can believe power management is active even though it is not. The tray text changes, but that is only visible on hover/inspection and is easy to miss.

**Recommended implementation:**

1. Queue the first failure notification when it occurs before startup display, then show it in `OnShown`; or remove the `startupShown` gate if the tray icon is already visible.
2. Alternatively track “notification already shown for this failure episode” separately from the retry count.
3. Add a regression test that simulates the first failure before `startupShown` becomes true, then verifies that exactly one notification is emitted after startup/retry.

---

### M-03 — Logging silently becomes ineffective for protected or shared installation locations

**Severity:** Medium  
**Area:** logging reliability / deployment behavior

**Evidence:**

- `AppLog` writes to `Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "KeepAwake.log")` at `KSaver/AppLog.cs:19-20`.
- All write/trim failures are swallowed at `KSaver/AppLog.cs:65-80`.
- The configuration tooltip explicitly tells users the log is in the application folder (`KSaver/KeepAwakeConfigurationForm.cs:48`).
- The single-instance mutex is session-local (`Local\...`) at `KSaver/Program.cs:20`, so two users on one machine can run the same installed executable concurrently.

**Problem:**

If KeepAwake is installed under `Program Files` or another directory not writable by the user, enabling logging appears to succeed but no log is written. Because failures are swallowed, there is no user-visible indication or fallback location. If multiple users run the same shared installation, they also share the same log path and can interfere with each other, especially during rotation.

**Impact:**

The logging feature can be unavailable exactly when diagnostics are needed. Users may change the setting and believe events are being recorded when they are not.

**Recommended implementation:**

1. Prefer a per-user writable location such as `%LOCALAPPDATA%\KeepAwake\logs\KeepAwake.log`.
2. If portable-application logging beside the executable is intentional, make that an explicit fallback/option and surface write failure in the UI or tray tooltip.
3. Create the log directory proactively and keep write failure state in memory rather than silently retrying forever.
4. Consider including the user/session in the filename if shared executable locations remain supported.
5. Update the tooltip once the behavior is decided.

---

### M-04 — Regression tests do not run in the default PowerShell on 64-bit Windows

**Severity:** Medium  
**Area:** test infrastructure / build architecture

**Evidence:**

- The project is forced to x86 at `KSaver/KeepAwake.csproj:9-10`.
- The test harness directly loads the built assembly at `KeepAwake.Tests.ps1:13`.
- Running the script with the default `powershell.exe` on this machine fails immediately with `BadImageFormatException` because the default shell is 64-bit and cannot load the x86 executable assembly.
- The same script passes when explicitly launched with `C:\Windows\SysWOW64\WindowsPowerShell\v1.0\powershell.exe`.

**Impact:**

The obvious test command fails on normal 64-bit Windows installations. This makes local validation and future CI setup error-prone. The x86-only target is also the root reason the x64 input-layout branch in the test is effectively unreachable for the produced assembly.

**Recommended implementation:**

Choose one of these approaches:

1. **Keep x86 intentionally:** detect `[IntPtr]::Size -ne 4` at the start of `KeepAwake.Tests.ps1` and either relaunch the script with SysWOW64 PowerShell or fail with a clear instruction.
2. **Prefer native architecture:** validate the x64 `SendInput` layout path and move the project/solution to AnyCPU (or another deliberate native target). This would also avoid dependence on WOW64/x86 emulation, which is especially relevant on ARM64 Windows.
3. Document the required test command regardless of the chosen approach.

---

### L-01 — Settings-load warnings can be overwritten by power-request warnings

**Severity:** Low  
**Area:** warning-state management

**Evidence:**

- Registry/load warnings are assigned to `settingsWarning` at `KSaver/KeepAwakeMainForm.cs:403`, `:432`, and `:448`.
- Power failure overwrites the same field at `KSaver/KeepAwakeMainForm.cs:821`.
- The first power request is evaluated inside initialization before `OnShown` displays the load warning.

**Problem:**

If saved settings are invalid and the initial power request also fails, the power error replaces the settings warning before `OnShown`. The user is never told that settings were discarded or defaulted.

**Recommended implementation:**

Use separate fields for persistent settings-load warnings and transient power-status warnings, or accumulate independent warnings in a list. Do not use the tray balloon text field as the storage mechanism for startup validation state.

---

### L-02 — Log rotation counting is off by one and replacement is non-atomic

**Severity:** Low  
**Area:** logging correctness

**Evidence:**

- `AppLog.Log` appends first, then evaluates `(entryCount ?? CountLines()) + 1` at `KSaver/AppLog.cs:69-74`.
- `CountLines()` at `KSaver/AppLog.cs:104-114` reads the file after the new line has already been appended.
- Rotation rewrites a temporary file and then uses `File.Copy(tempPath, LogPath, true)` at `KSaver/AppLog.cs:120-128`.

**Problem:**

When `entryCount` is first initialized, it is one greater than the actual number of lines. Rotation therefore starts when the actual file reaches 15,000 lines rather than when the count exceeds 15,000 as documented. The functional impact is small, but the invariant is wrong.

The rewrite is also non-atomic. A crash or power loss during replacement can leave a partially copied or otherwise damaged log. Since this is only a diagnostic log this is not catastrophic, but it can erase exactly the history needed after a crash.

**Recommended implementation:**

1. Initialize the count before appending, or assign the post-append count without adding one twice.
2. Use an atomic replacement strategy where available (for example `File.Replace` with a backup on .NET Framework), or at least implement a documented recovery path for `.tmp` files.
3. Add tests with a pre-populated log at exact boundary counts.

---

### L-03 — Logging behavior is not meaningfully covered or isolated by the regression harness

**Severity:** Low  
**Area:** test coverage / test isolation

**Evidence:**

- The current tests only inspect `AppLog.Enabled` and the backing `loggingEnabled` field at `KeepAwake.Tests.ps1:479-484`.
- There are no assertions for initial registry loading, file creation, line formatting, trimming boundaries, malformed format strings, or write failure behavior.
- `AppLog` derives its path from `AppDomain.CurrentDomain.BaseDirectory`. When the assembly is loaded into PowerShell, that directory is the PowerShell installation directory, not the KeepAwake output directory.

**Impact:**

The logging implementation can regress without failing the test suite. In addition, running tests elevated could theoretically create or modify `KeepAwake.log` in the PowerShell installation directory because write failures are otherwise silent.

**Recommended implementation:**

1. Make the log directory/path injectable or internally configurable for tests.
2. Add temp-directory tests for first write, append, exact rotation thresholds, malformed format strings, and disabled logging.
3. Reset static logger state at test teardown.
4. Keep file-system side effects out of system directories and the user's real log.

---

### L-04 — Fatal exceptions bypass the new logging infrastructure

**Severity:** Low  
**Area:** diagnostics / crash handling

**Evidence:**

`Program.Main` logs startup and exit at `KSaver/Program.cs:23-27`, but there is no `Application.ThreadException` or `AppDomain.CurrentDomain.UnhandledException` registration.

**Problem:**

Constructor failures, timer-event failures, resource failures, and unexpected UI exceptions can terminate or interrupt the application without being captured in `KeepAwake.log`. That limits the usefulness of the new logging feature for the failures most needing diagnosis.

**Recommended implementation:**

Register WinForms and AppDomain exception handlers before `Application.Run`. Log enough exception detail to diagnose the fault, then preserve the normal exception behavior. Add a test or smoke check that verifies exception-handler registration without intentionally crashing the test process.

## Implementation order suggested

1. M-04 — make the regression harness runnable in the normal development workflow first.
2. M-01 — prevent or clearly surface no-op keep-awake configurations.
3. M-02 and L-01 — fix power-warning notification state and split settings warnings.
4. M-03, L-02, and L-03 — redesign logger location/rotation together and add isolated tests.
5. L-04 — add crash-exception logging after the logger destination behavior is settled.

## Open decisions for the maintainer

- Should logging be portable beside the executable, per-user under `%LOCALAPPDATA%`, or configurable?
- Is `Keyboard input = None` valid only when power management is enabled, or should the no-op combination remain allowed with explicit confirmation?
- Is x86 a deliberate runtime compatibility requirement? If not, AnyCPU/native targeting appears preferable now that the input marshaling tests account for both pointer widths.
- Should empty schedules be rejected as invalid, or merely produce a warning because they may be used as a deliberate “temporarily inactive” preset?

## Release hygiene note

`KSaver/AppLog.cs` is currently untracked in the working tree. Ensure it is added before committing the logging implementation.
