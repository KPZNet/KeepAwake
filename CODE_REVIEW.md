# KeepAwake code review

Date: 2026-12-05

## Scope and verification

Reviewed the application entry point, main form, configuration form, About form, designer code, project/solution configuration, and assembly metadata. The original review below describes the pre-fix code; its source line numbers are historical. Implementation results and current verification are recorded at the end of this document.

- `dotnet build KeepAwake.sln --no-restore -c Release` succeeded with **0 warnings and 0 errors**, using the installed .NET SDK 10.0.403 and existing restore assets. This does not verify a clean restore.
- Isolated PowerShell/.NET checks confirmed the default numeric-control range, rejection of a zero timer interval, failure of the current overnight-window expression, and culture-dependent date parsing.
- KeepAwake itself was not launched: its constructor writes the registry and enables input simulation. Tray behavior, actual sleep prevention, and long-running resource growth were assessed from source, not end-to-end execution.
- No automated test project or repository review/build guidance was found.

Severity: **High** = crash or significant reliability issue; **Medium** = functional defect or lifecycle risk; **Low** = polish/maintainability. Findings below distinguish reproduced primitives from source-level conclusions.

## Findings

### 1. High — UI permits zero intervals that throw and can persist a broken startup configuration

**Locations:** `KSaver/KeepAwakeConfigurationForm.Designer.cs:77-87,148-159`; `KSaver/KeepAwakeConfigurationForm.cs:107-110,139`; `KSaver/KeepAwakeMainForm.cs:125-154,255-257`.

Neither numeric input sets `Minimum`, so both accept zero (the WinForms default range is 0–100). Applying an enabled configuration with “Fire Every” = 0 assigns zero to `KeyStrokeTimer.Interval`. Enabling “Disable After” with 0 hours similarly assigns zero to `PauseAfterTimer.Interval`. Both setters throw `ArgumentOutOfRangeException`; there is no validation or local recovery.

A disabled configuration can save these zero values because timer initialization is skipped. Starting the application afterward or selecting Start then reaches the invalid interval. When saved with the application enabled through another path, invalid registry values also affect startup.

**Verification:** Isolated construction of a WinForms `NumericUpDown` returned minimum 0 and maximum 100; assigning `Timer.Interval = 0` threw `ArgumentOutOfRangeException`.

**Recommendation:** Set positive UI minima, validate again before updating live state or saving, and validate persisted values on load. Reject invalid settings without disabling the previously working timer configuration.

### 2. High — Every tray flash leaks native icon resources and undisposed bitmaps

**Locations:** `KSaver/KeepAwakeMainForm.cs:560-573,598-608`; related unused helper at `577-592`; cleanup at `KSaver/KeepAwakeMainForm.Designer.cs:14-20`.

Each keystroke or tray double-click calls `SetIconToBlack`, which creates two bitmaps and obtains a native icon using `GetHicon()`. Neither bitmap is disposed. The returned `Icon.FromHandle(...)` does not own the native handle, and the handle is never released with `DestroyIcon`. This causes native icon resources to accumulate during normal long-running use; finalization cannot release that unowned HICON. `originalBitmap` is not even used after its dimensions are read.

The cloned `colorIcon` and generated `grayIcon` are also not explicitly disposed by the form. `InvertIconColors`, although currently unused, repeats the bitmap/native-handle ownership problem.

**Recommendation:** Generate and cache the flash icon once, use `using` for temporary bitmaps, clone borrowed icons before releasing their HICON, and explicitly dispose owned cached icons at shutdown after animation stops. The existing grayscale conversion already demonstrates the clone/`DestroyIcon` pattern.

**Verification:** Source-level ownership analysis; no long-duration handle-count measurement was performed.

### 3. Medium — Tray animation runs on uncoordinated worker threads and outlives form disposal

**Locations:** `KSaver/KeepAwakeMainForm.cs:460-467,555-573`; `KSaver/KeepAwakeMainForm.Designer.cs:14-20`.

`FlashTrayIcon` starts an untracked `Task.Run` that changes the same `NotifyIcon` used by the UI thread, reads mutable schedule state, and accesses cached icons. The form does not cancel or await these tasks before disposing its components. Rapid double-clicks can also run multiple independent animations concurrently. A worker can therefore update the tray during/after disposal or overwrite a more recent state update. Task failures are not observed.

`NotifyIcon` is a component rather than a `Control`, so the usual cross-thread-control exception is not a reliable way to detect this problem; the issue is shared state, unsupported thread-safety assumptions, and missing lifecycle coordination.

**Recommendation:** Animate with one component-owned WinForms timer on the UI thread, ignore/coalesce overlapping requests, and stop the animation before disposing icons. Replace the worker-thread `Thread.Sleep` loop rather than merely wrapping it in exception handling.

**Verification:** Source-level concurrency analysis; no shutdown race was deliberately triggered.

### 4. Medium — Overnight schedule windows silently never become active

**Locations:** `KSaver/KeepAwakeMainForm.cs:306-322`; `KSaver/KeepAwakeConfigurationForm.cs:117-139`.

The configuration accepts independent From/To times, but the comparison requires `now > from && now < to`. For a window such as 22:00–06:00, no time can satisfy both conditions. The application accepts the schedule but never fires within it. Equal start/end times also produce an empty window, without an explanation to the user.

**Verification:** Evaluating the exact expression for 22:00–06:00 returned false at both 23:00 and 01:00.

**Recommendation:** Either explicitly reject overnight/equal windows with a clear validation message, or implement wraparound windows. If supporting overnight schedules, define whether the post-midnight segment belongs to the starting day's selection or the current day. Prefer a documented half-open interval such as `[from, to)` and evaluate all checks using one captured current time.

### 5. Medium — Saved dates depend on Windows culture and can prevent startup after a locale change

**Locations:** `KSaver/KeepAwakeMainForm.cs:193-200,224-241,267-289`; picker assignment at `KSaver/KeepAwakeConfigurationForm.cs:70-77`.

Schedule values are saved with parameterless `DateTime.ToString()` and loaded with `DateTime.Parse()`. A date saved in one Windows culture can be misinterpreted or fail under another. These fields represent recurring times, but unnecessary calendar dates are persisted too. An exception occurs in the main form constructor, before the user can open configuration to repair it.

**Verification:** `12/5/2026 8:00:00 AM` saved under en-US parsed as May 12 under en-GB; `12/25/2026 8:00:00 AM` threw `FormatException` under en-GB. The changed date alone does not affect the current time-of-day comparison, but outright parsing failure prevents startup.

**Recommendation:** Persist time-of-day in a culture-independent form (for example, minutes/seconds since midnight or an invariant `TimeSpan`). Use validated parsing and migration for old settings, with a safe per-field fallback. Construct default times numerically rather than parsing English AM/PM strings.

### 6. Medium — Registry settings are trusted without type, range, or access-error handling

**Locations:** `KSaver/KeepAwakeMainForm.cs:177-210,251-299`; `KSaver/KeepAwakeConfigurationForm.cs:41-42,70-77`.

Registry values are directly cast from `object` to `int`/`string` and then to `ushort`. A wrong registry value kind throws; negative or oversized numbers can wrap during conversion. Nonzero intervals outside the supported UI range can start successfully but later throw when assigned to a numeric input. A persisted pause duration of 597 hours overflows the signed 32-bit millisecond calculation, even though this duration cannot be entered through the normal UI. Parsed dates outside the pickers' supported range can also break opening configuration.

Registry access and saving are unguarded, so denied access or an I/O failure can abort startup or an ordinary Start/Stop/configuration action. Keys are only closed on the successful path.

**Recommendation:** Centralize settings loading/validation; check registry kinds, numeric ranges, flags, and picker compatibility before use. Use checked duration conversion and suitable upper bounds. Dispose registry keys with `using`, and handle persistence failures at the settings boundary with actionable feedback. Keep this separate from the positive-minimum UI fix in finding 1.

**Verification:** Source-level failure-path analysis. No user's registry values or permissions were modified.

### 7. Medium — Scheduled activity can start late or be missed entirely

**Locations:** `KSaver/KeepAwakeMainForm.cs:142-145,317-319,421-432`.

The keystroke timer runs at a fixed interval starting at application initialization; entering a schedule does not cause an immediate action. The separate 30-second refresh timer updates only the icon. For example, with a 10-minute fire interval and a two-minute schedule between timer ticks, no keystroke is generated during the entire allowed window. The icon may show active despite there being no actual keep-awake action. Starting the app or pressing Start also waits a complete interval before the first keystroke.

Even outside schedules, if the chosen interval is longer than the system idle timeout, periodic input will not reliably prevent sleep. The default is three minutes, but the UI permits up to 100 minutes without warning.

**Recommendation:** Detect inactive-to-active transitions and act immediately. Separate schedule evaluation from the periodic heartbeat. Document/validate interval constraints, or replace input simulation with an OS power request as discussed below. Verify behavior with short schedule windows and a machine idle timeout shorter than the configured interval.

**Verification:** Source-level timer-flow analysis; system power settings were not changed.

### 8. Medium — Configuration dialog can restore stale enabled state after automatic pause

**Locations:** `KSaver/KeepAwakeMainForm.cs:501-504,527-531`; `KSaver/KeepAwakeConfigurationForm.cs:91-101,112,139`.

Opening configuration copies `AppEnabled` into the Enabled checkbox. `ShowDialog` continues pumping WinForms timer messages, so `PauseAfterTimer` can disable the application while the dialog remains open. The checkbox does not receive that state change. Pressing OK/Apply then passes the old checked state back to `UpdateValues`, re-enabling the application and restarting the pause countdown without the user explicitly choosing to resume.

Separately, every Apply restarts both timers through `Initialize`, even if settings are unchanged. Repeatedly applying cosmetic/schedule adjustments postpones the configured disable deadline.

**Recommendation:** Distinguish user-edited configuration from live run state, refresh runtime state changes in an open dialog, and only reset the deadline when explicitly intended. Consider storing an absolute pause deadline rather than restarting a relative timer on every settings update. If resetting on Apply is intended, state that behavior in the UI.

**Verification:** Source-level modal-message-loop and state-flow analysis; not exercised against the running app.

### 9. Low — Modal forms are not deterministically disposed

**Locations:** `KSaver/KeepAwakeMainForm.cs:527-540`.

Configuration and About forms are created and shown using `ShowDialog()` without a `using` block or explicit `Dispose`. Modal dialogs require caller-managed disposal; closing them does not provide the same disposal behavior as closing an ordinary modeless form. Repeated opening leaves cleanup of controls and native resources to later collection/finalization.

**Recommendation:** Wrap each dialog in `using` and pass the parent form to `ShowDialog(this)` for explicit ownership.

### 10. Low — About dialog disagrees with assembly identity/version

**Locations:** `KSaver/KeepAwakeAbout.Designer.cs:58`; `KSaver/Properties/AssemblyInfo.cs:8-13,35-36`.

The About dialog displays KeepAwake Version 1.0, but the assembly/file version is 2.0.0.0 and the assembly title/product are still KSaver. This makes installed-version identification and support diagnostics less reliable.

**Recommendation:** Use one version source for the About dialog and executable metadata; update legacy product naming intentionally.

## Optimization and design improvements

These are recommendations, not additional confirmed defects.

1. **Consider Windows power-management APIs instead of injecting F24.** An explicit power request (such as `SetThreadExecutionState` with the appropriate system/display flags) communicates the application's intent without generating global input that foreground programs can bind to. Define whether the display should remain on; release the request on Stop, schedule exit, pause, and shutdown. Persistent execution-state requests are thread-associated, so keep their lifecycle on a consistent thread. Such APIs do not override all lock/security policies; document the intended behavior rather than promising to defeat them.
2. **Extract a testable settings model and scheduling function.** Replace ushort flags with booleans, duplicate schedule fields with a small collection, and weekday fields with a suitable day mask/collection. Pass a single explicit current time into scheduling logic so midnight, boundary, and overnight tests are deterministic.
3. **Avoid redundant icon updates and allocations.** Cache the black flash icon and only assign the tray icon when the visual state changes. Once transition scheduling is reliable, consider replacing unconditional polling with the next known boundary, while still handling clock/resume changes.
4. **Separate persistence from runtime transitions.** `Initialize` currently resets timers, updates menus/icons, and writes every registry setting during construction, Start, Stop, automatic pause, and Apply. Save durable configuration only when it changes; explicitly decide whether enabled/paused state should persist across launches. Keep settings migration and validation out of the form's control-update code.
5. **Consolidate defaults and cleanup dead code.** Main-form field defaults, registry defaults, and configuration-form defaults differ. Keep one validated default settings instance. Unused imports, virtual-key constants, `InvertIconColors`, and empty About event handlers add noise. No cleanup was performed during this review.
6. **Add regression coverage and a clean-build check.** The solution currently contains only the application project. Add tests around schedule membership and settings conversion, plus Windows integration checks for timers, dialog lifecycle, and resource ownership. A successful incremental/no-restore build alone cannot detect these behavioral problems.

## Suggested implementation order

1. Prevent zero/invalid interval failures and make saved settings recoverable (findings 1, 5, 6).
2. Fix native resource ownership and serialize animation/disposal (findings 2, 3, 9).
3. Define scheduling semantics and make activation timely (findings 4, 7).
4. Resolve pause/configuration state semantics (finding 8).
5. Correct metadata and consider the design improvements after behavior is covered by tests.

## Suggested regression checklist

- Apply enabled settings with zero minutes, zero pause hours, and valid minimum/maximum values; invalid inputs must not disrupt the working state.
- Load missing, wrong-kind, malformed, negative, oversized, and legacy-culture settings using isolated test storage, not the real user's settings.
- Test same-day, overlapping, disabled, equal-time, overnight, exact-boundary, and weekday-crossing schedules.
- Start immediately before/inside a short schedule; verify an activation action occurs even when no periodic tick falls within it.
- Leave configuration open across the automatic pause deadline, then press Apply/OK; confirm the intended runtime state.
- Rapidly request flashes and exit during animation; verify no background access after disposal.
- Run repeated flashes and dialog open/close cycles while tracking native handle/GDI counts; counts should stabilize.
- Test actual idle/sleep behavior, clock changes, suspend/resume, and relevant Windows session transitions on a test machine.

## Fix implementation results — 2026-12-05

All ten findings have been addressed in the implementation. The optional architectural refactors listed above were not all undertaken. Original findings remain intact for traceability.

| Finding | Implemented fix | Verification/result |
| --- | --- | --- |
| 1 — zero intervals | Both numeric controls explicitly accept 1–100. `UpdateValues` validates before mutating live state. Invalid intervals, durations, and flags from storage fall back to defaults. Minute conversion is checked; pause timing no longer multiplies arbitrary hours into an integer interval. | Regression checks reject zero, values above 100, 597 hours, and invalid flags; positive control minima verified. |
| 2 — native resource leaks | Flash icon is generated once and cached. Black and inverted icon helpers dispose temporary bitmaps and clone the icon before releasing the native HICON in `finally`. Main-form disposal releases owned cached color/gray/black icons. | Stress-tested 200 conversions through each of the three icon helpers (600 total): USER resources 16 → 16; GDI resources 18 → 18. |
| 3 — worker-thread animation | Replaced `Task.Run`/`Thread.Sleep` with a component-owned 100-ms WinForms timer. All animation runs on the UI thread, overlapping requests are coalesced, and a shutdown guard prevents further animation. Component disposal stops/disposes timers before cached icon cleanup. | Tests exercise cached-icon use, overlapping requests, four-step completion, restored schedule state, and shutdown rejection. Full visible-tray exit testing remains manual. |
| 4 — overnight schedules | Added wraparound membership with inclusive starts and exclusive ends. The post-midnight portion belongs to the window's starting day. Enabled equal-time windows are rejected by configuration validation; existing equal-time stored windows remain empty until corrected. | Tests cover same-day/overnight boundaries, the next morning, inactive starting days, equal bounds, and disabled windows. |
| 5 — culture-sensitive dates | Saves schedule values as invariant `HH:mm:ss` strings. Loads that format first, then attempts legacy current-culture and invariant parsing; malformed values use per-field defaults. All loaded/applied times are normalized to 2000-01-01 so irrelevant dates cannot break the time pickers. Defaults are constructed numerically. | Invariant loading verified under en-US, en-GB, de-DE, and ja-JP; legacy US date/time loads under en-GB; malformed/wrong-kind values safely fall back. Legacy formats not recognized by these parsers fall back rather than crash. |
| 6 — untrusted registry values/access | Registry keys use `using`. Numeric reads require an actual integer within the permitted range, rather than unchecked casts. Registry I/O/access/security errors are handled at the load/save boundary, with user feedback. Startup no longer rewrites the settings. Failed saves leave current-session settings active and report that persistence failed. | Missing, negative, zero, oversized, wrong-kind, and valid numeric reads tested using a uniquely named temporary test key, removed afterward. Real KeepAwake settings were untouched. Permission failures were source-reviewed, not induced against the user's registry. |
| 7 — delayed/missed activation | A one-second activity monitor detects schedule entry separately from the heartbeat and fires immediately on inactive→active transitions, including Start/startup. A continuous Windows system/display execution-state request holds the system/display awake while active, so long heartbeat intervals no longer leave idle-timeout gaps. Requests are released on Stop, pause, schedule exit, and form disposal; failed requests are reported in the tray tooltip and retried. Existing F24 heartbeat behavior is retained. | Schedule predicates and timer setup are covered by regression checks; power-request transitions and real sleep/display behavior require manual testing on a test machine. WinForms timers remain subject to UI message-loop delays and suspend; they do not wake a sleeping machine. |
| 8 — stale enabled state/deadline reset | Added an enabled-state event so an open configuration dialog reflects automatic pause and unsubscribes on disposal. Pause uses an absolute UTC deadline, preserved across unchanged Apply operations and unrelated changes. Changing enabled state, pause enablement, or pause duration intentionally resets it. | Tests verify repeated initialization preserves the exact deadline and the dialog updates its Enabled checkbox when runtime state changes. A real modal session spanning an automatic pause deadline remains an integration check. |
| 9 — modal dialog disposal | Configuration and About dialogs now use `using` and `ShowDialog(this)`. Configuration also cleans up its parent event subscription and tooltip components. | Both forms construct and dispose successfully in the regression suite; parent subscription cleanup is exercised during configuration disposal. Repeated visible open/close cycles remain a manual integration check. |
| 10 — version/identity mismatch | Assembly title/product are now KeepAwake. About reads product name/version from the built assembly's file metadata, not a hard-coded label, and autosizes to fit. Existing assembly/file version remains 2.0.0.0. | Regression check confirms About displays KeepAwake and the compiled product version. |

### Verification performed after fixes

- `dotnet build KeepAwake.sln --no-restore -c Release`: **passed, 0 warnings / 0 errors**.
- `dotnet build KeepAwake.sln --no-restore -c Debug`: **passed, 0 warnings / 0 errors**.
- `git diff --check`: **passed**.
- `KeepAwake.Tests.ps1`: **50 regression checks passed** against each of the Release and Debug assemblies, including the 600-conversion resource stress check above.
- Tests avoid the real main-form constructor and never call its keystroke or Windows power-request paths. They instantiate configuration/About without showing them, use an isolated temporary registry key, and dispose test-owned timers, controls, and icons.
- The test host explicitly resolves the resource dependency because PowerShell does not use the application's executable binding redirects. This is test-host plumbing, not an application configuration change.

### Re-running regression checks

Build first, then use **32-bit Windows PowerShell** to match the application's x86 target:

```powershell
dotnet build KeepAwake.sln --no-restore -c Release
& "$env:WINDIR\SysWOW64\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -File .\KeepAwake.Tests.ps1
```

This machine blocks script files by default. For this session the user explicitly approved a process-only override, so the tests were run with `-ExecutionPolicy Bypass` added to that command. No saved execution policy was changed. Use that override only when approved under the environment's policy. To test Debug, build Debug and pass `-Configuration Debug` to the script.

### Remaining manual verification and limits

- Actual system/display idle prevention, request release, clock changes, resume, session transitions, and policy-controlled locking have not been tested end-to-end. Windows power requests do not override security/lock policies or guarantee activation while asleep.
- Visible tray animation during application exit and repeated modal dialog cycles have not been exercised through the desktop UI. The isolated animation/resource checks passed, but they do not substitute for long-running UI testing.
- Denied registry access and a modal dialog left open across the real pause deadline were not deliberately induced. The guarded paths and event wiring were reviewed, with underlying validation/deadline/dialog state behavior tested separately.
- Builds used existing restore assets; no clean restore or package upgrade was performed.

Changed application files: `KSaver/KeepAwakeMainForm.cs`, `KSaver/KeepAwakeConfigurationForm.cs`, `KSaver/KeepAwakeAbout.cs`, and `KSaver/Properties/AssemblyInfo.cs`. Added `KeepAwake.Tests.ps1` and updated this report. No application settings were changed during verification.

## Windows power-management addition explained

### Purpose

Previously, KeepAwake depended on periodically simulating an F24 keystroke. That leaves a gap: if Windows is configured to sleep after two idle minutes but KeepAwake fires every ten minutes, the computer can sleep before the next keystroke.

When the optional **Use Windows power management** checkbox is checked, the implementation also tells Windows explicitly that the application needs the system and display to stay awake. This request remains in effect between keystrokes, rather than depending on the configured fire interval. It does not change the user's power plan, registry power settings, or idle timeout configuration.

### Checkbox and saved preference

In **Configure → KeepAwake Settings**, check **Use Windows power management** and click **Apply** or **OK** to enable this feature. Uncheck it and apply to release any existing request while keeping the F24 behavior available. Cancel discards changes that have not already been applied.

The checkbox defaults to **unchecked**, including when upgrading settings that do not yet contain the preference. Its value is saved as the validated DWORD `UsePowerManagement` (0 or 1) in the existing `HKEY_CURRENT_USER\KeepAwake` settings key. Missing, invalid, or wrong-kind values default to off.

| Checkbox | KeepAwake/schedule state | Behavior |
| --- | --- | --- |
| Unchecked | Active | F24 behavior only; no system/display power request. |
| Checked | Active | Continuous system/display request plus the existing F24 behavior. |
| Either | Stopped, automatically paused, or outside all enabled schedule windows | No new F24 input and no desired power request; an existing request is released. |

Changing this checkbox does not reset the automatic-pause deadline or restart an unchanged keystroke timer. It does not itself trigger an extra F24 keystroke when the application is already active.

### API and flags

The application calls `SetThreadExecutionState` from `kernel32.dll`, declared in `KSaver/KeepAwakeMainForm.cs`.

When actively keeping awake with the checkbox enabled, it calls:

```csharp
SetThreadExecutionState(Continuous | SystemRequired | DisplayRequired);
```

| Code constant | Windows flag | Meaning |
| --- | --- | --- |
| `Continuous` (`0x80000000`) | `ES_CONTINUOUS` | Keep these execution requirements associated with the calling thread until changed or the thread exits. Without this flag, the call would merely reset the relevant idle timers. |
| `SystemRequired` (`0x00000001`) | `ES_SYSTEM_REQUIRED` | Request that Windows avoid automatic system sleep due to inactivity. |
| `DisplayRequired` (`0x00000002`) | `ES_DISPLAY_REQUIRED` | Request that Windows avoid automatically switching off the display due to inactivity. |

**When enabled, this feature requests that both the computer and display stay awake.** There is no separate display-only/system-only option in the configuration UI. Holding the display on can increase battery consumption; click Stop or use scheduling/automatic pause when the request is not needed.

This uses the execution-state API, not a separate power-request handle created with `PowerCreateRequest`/`PowerSetRequest`.

### When the request is enabled

`RefreshActivity()` evaluates the application's current state. The request is enabled when:

- **Use Windows power management** is checked and applied; and
- KeepAwake is enabled; and
- scheduling is disabled, or the current time belongs to an enabled schedule window on an applicable day.

Evaluation happens during initialization/Start/settings application, on active heartbeat ticks, at the next schedule boundary or pause deadline, and after clock/time-zone changes or resume. The next-event scheduling timer replaces the former one-second activity poll. A schedule does not have to wait for the next multi-minute heartbeat. On an inactive-to-active application transition, the application also sends an immediate F24 keystroke, independently of whether the optional power request is enabled or succeeds.

The cached `powerRequestActive` field records the last successfully applied power-request state; `wasActive` separately tracks application/schedule activity for F24 activation. As long as the desired power state matches `powerRequestActive`, the application does not repeatedly reissue the same persistent execution-state request. Separating the two states allows checkbox changes and power-API failures without suppressing or duplicating F24 activation.

These checks use WinForms timers rather than a real-time scheduler: UI message-loop delays and suspension can delay processing. Each callback reevaluates the current state and rearms the next applicable event instead of replaying missed boundaries.

### When the request is released

To clear its system/display requirements, the application calls:

```csharp
SetThreadExecutionState(Continuous);
```

This happens when the checkbox is unchecked and applied, or when the application transitions to inactive because of Stop, automatic pause, or leaving all applicable schedule windows. The form's `Disposed` handler also calls it during normal cleanup if a request is recorded as active. If the feature has never acquired a request, leaving it unchecked makes no power-API calls.

Clearing the request restores normal Windows idle-policy behavior; it does **not** explicitly put the computer to sleep or immediately turn off the display. Other applications may have their own active requests. If the process exits unexpectedly, its UI thread terminates and its thread-associated execution requirements do not become permanent power-plan changes.

### Why calls stay on the UI thread

Execution-state requirements belong to the **calling thread**. Setting them on a short-lived worker and clearing them on a different thread would not manage the same thread's state reliably.

The application's normal activation, timer, Stop/pause, and disposal paths run on its WinForms UI thread. Tray flashing now uses a UI-thread timer too; it no longer starts independent background tasks. Any future change that invokes these application-state methods from a worker must marshal the call to the UI thread.

### Relationship to the existing F24 behavior

The power-management request is an addition, not a replacement for the keystroke feature:

- When enabled, the Windows request protects against idle sleep/display-off between keystrokes.
- F24 is still sent on application activation and at the configured “Fire Every” interval while active, whether the checkbox is checked or not. With the checkbox off, an interval longer than the Windows idle timeout can still allow idle sleep.
- The power API itself does not simulate keyboard/mouse input, but the retained F24 feature still does. Foreground applications can potentially respond to that input.
- Tray flashing remains associated with F24 firing or a tray double-click, not with schedule/deadline checks.

Consequently, changing “Fire Every” changes the keystroke frequency, not the duration of the continuous Windows execution requirement.

### Failure handling

`SetThreadExecutionState` returns zero on failure. During an activity transition, the application then:

1. Sets the tray tooltip to `KeepAwake: power request failed`.
2. Leaves `powerRequestActive` unchanged and arms a one-shot retry with backoff of 5, 10, 20, 40, then at most 60 seconds while the desired and last successful power states differ. F24 activity proceeds independently. This also retries a failed release after unchecking the option. A successful operation or cancellation clears the retry; a changed desired state is evaluated immediately.
3. Records a warning that can be displayed by the startup `OnShown` handler if the failure occurs before that handler runs.

A later successful transition restores the normal tooltip. A failure occurring after startup is indicated through the tooltip; it does not open a new warning dialog. The normal-disposal release call is best-effort and its return value is not checked; thread termination also ends the requirement.

### What this does not guarantee

- It does not prevent deliberate user sleep/shutdown actions, guarantee behavior when closing a laptop lid, or override critical-battery actions and administrative policies.
- It does not bypass Windows locking, authentication, or screensaver policies. `SetThreadExecutionState` itself does not stop a screensaver; the separate F24 behavior should not be treated as a guarantee either.
- It does not guarantee a particular presence status in chat/collaboration applications.
- It does not wake a sleeping computer to begin a schedule. No wake timer has been added.
- It does not guarantee exact schedule boundaries while the UI thread is blocked or the machine is suspended.

### Verification status

After adding the opt-in checkbox, Debug and Release builds both passed with **0 warnings and 0 errors**. The expanded regression suite passed **76 checks in each configuration**, including:

- Checkbox defaults off, reflects saved on/off values, and fits in the expanded settings group without overlapping the schedule.
- Missing, malformed, and out-of-range saved power preferences default off.
- Checking while active acquires a request; unchecking releases it without duplicating F24 activation.
- Schedule exit and application disablement release the request; schedule entry reacquires it when checked.
- Failed acquisition/release attempts retry, while F24 activation remains independent.
- Existing icon stress tests still show no USER/GDI growth across 600 conversions (16 → 16 / 18 → 18).

Power-transition tests override the small native-call boundary and F24 method, so these checks do **not** make real power requests or inject keystrokes. Test registry values use an isolated temporary key, not the user's KeepAwake settings. Actual sleep/display prevention, visible UI interaction, and request release still require manual verification on a test machine. The earlier 50-check results above describe the suite before this checkbox enhancement.

A useful manual check is to run `powercfg /requests` in a suitably authorized terminal while KeepAwake is active, then compare the output after Stop, schedule exit, and application exit. Check the SYSTEM and DISPLAY request listings; formatting and attribution may vary by Windows version. This command inspects requests rather than changing the power plan. Also verify actual idle behavior, since a listed request alone does not prove how every device or policy will behave.

## F24 input modernization — SendInput

The default F24 heartbeat uses `SendInput` instead of the obsolete `keybd_event` API. The subsequently added input-method selector can choose `keybd_event` instead (see the next section). With SendInput selected, the application sends one F24 press/release pair per heartbeat in a single native call, not an additional keystroke through both APIs.

- Both records use `INPUT_KEYBOARD` (type 1), virtual key `VK_F24` (`0x87`), and scan code zero.
- The press uses flags zero; the release uses `KEYEVENTF_KEYUP` (`0x0002`). F24 is not marked as an extended key.
- The managed interop structures include the complete native INPUT union and pointer-sized extra-information fields so that `Marshal.SizeOf` and alignment match the Windows API. The current x86 build's INPUT size is 28 bytes. Mouse/hardware union members exist only to represent the native structure correctly; no mouse-movement or hardware-input events are generated.
- `SendInput`'s inserted-event count is checked. The tray flashes only when both events are accepted. A short/failed insertion is written to diagnostic trace output with the captured Win32 error; this does not open a blocking dialog.
- If only the first event was accepted, the code attempts one additional F24 key-up to avoid leaving the synthetic key pressed. This recovery is best-effort, not a second heartbeat, and cannot guarantee release if Windows also rejects the recovery event.
- Scheduling, Start/Stop, automatic pause, fire interval, and the independently optional Windows power-management request are unchanged. Input remains disabled outside the allowed active state or during shutdown.

`SendInput` is still synthetic input. Windows integrity restrictions can block injection into higher-integrity applications, and the API does not reliably identify such blocking through the last-error code. This change does not guarantee application presence detection or override locking/security policies.

### Verification results

- Debug and Release builds: **passed, 0 warnings / 0 errors**.
- Expanded regression suite: **95 checks passed in each configuration**, including all previous scheduling, checkbox, resource, and settings checks.
- New checks validate the two keyboard records, F24 key/flags, native struct size/offsets, one-batch success behavior, blocked/partial insertion handling, recovery key-up, success-only flashing, and suppression while stopped, outside schedules, or shutting down.
- Native input calls are overridden in tests, so no real keyboard input or power request was generated. End-to-end delivery to Windows/foreground applications still requires manual testing.
- The 600-conversion icon stress check remained stable: USER resources 16 → 16 and GDI resources 18 → 18. The 50/76/95-check totals describe earlier implementation milestones; the latest result follows below.

## Selectable F24 keyboard input method

Configure now includes a **Keyboard input** drop-down under **KeepAwake Settings**:

- **SendInput** — the default and recommended choice. Sends the F24 press/release pair in one batch, checks the inserted-event count, and retains the best-effort partial-insertion key-up recovery described above.
- **keybd_event** — the restored legacy option. Makes one F24 key-down call followed by one F24 key-up call. Both use scan code zero; the press uses flags zero and the release uses `KEYEVENTF_KEYUP`. F24 is not marked as an extended key. Extra information uses a pointer-sized zero value in the native declaration.

Select a method and click **Apply** or **OK**. Only the selected API runs for a heartbeat; they are never combined, and a failed SendInput does not silently fall back to keybd_event. Switching methods while already active affects subsequent heartbeats without itself adding an extra heartbeat or resetting the automatic-pause deadline. Cancel discards an unapplied selection.

The choice is saved as DWORD **KeyboardInputMethod** in `HKEY_CURRENT_USER\KeepAwake`: `0` for SendInput, `1` for keybd_event. Missing, wrong-kind, or out-of-range stored values fall back to SendInput. Invalid values passed to the application update method are rejected before changing runtime settings or saving.

Both methods follow the same scheduling, Start/Stop, automatic-pause, fire-interval, and shutdown guards. The separate **Use Windows power management** checkbox remains independent of this selection. No mouse activity was added.

### Legacy API limitation

Unlike SendInput, `keybd_event` returns no inserted-event count or success indication. Its tray flash means that the calls were issued, not that Windows or a foreground application confirmed receipt. Both methods generate synthetic keyboard input and are subject to Windows input restrictions; neither guarantees presence detection or bypasses lock/security policy.

### Verification results

- A selector regression test was run before implementation and failed as expected because the UI choice did not exist.
- Debug and Release builds passed with **0 warnings / 0 errors**.
- **118 regression checks passed in each configuration**, including the previous SendInput and power-management tests.
- Added checks cover selector options/default/layout, initialization from each saved choice, validated stored input-method values, rejection before mutation of an unsupported method, legacy F24 press/release ordering, mutually exclusive API dispatch, switching back to SendInput, and suppression of legacy input while stopped/outside schedules/shutting down.
- Both native keyboard APIs and the power API are overridden in tests. No actual keystrokes, power requests, or real KeepAwake settings changes were made during verification. End-to-end delivery and visible UI interaction remain manual checks.
- The 600-conversion icon stress check remained stable: USER 16 → 16; GDI 18 → 18.

## Next-event scheduling — replacing one-second polling

The former one-second schedule and pause checks have been replaced with next-event scheduling. The earlier implementation/results sections above are historical milestones; this section describes the latest timer behavior.

### Timer responsibilities

| Timer | Current behavior |
| --- | --- |
| Schedule/deadline timer (existing `IconRefreshTimer`) | Waits directly for the earliest effective schedule transition or automatic-pause deadline. Stops in its callback, reevaluates current state, and rearms for the next event. Remains disabled when no event is pending. |
| F24 heartbeat (`KeyStrokeTimer`) | Runs at the configured minute interval only while actively keeping awake. Stops outside applicable schedule windows or when disabled/paused. Schedule entry still sends one immediate F24 pair and starts the periodic heartbeat. |
| Power retry (existing `PauseAfterTimer`) | No longer polls the pause deadline. Runs only after a failed power request/release, using a one-shot retry with 5/10/20/40/60-second capped backoff. Success, cancellation, or a change in desired state clears/recalculates the retry. |
| Tray animation (`flashTimer`) | Unchanged: runs at 100 ms only for the short tray-flash animation. |

The older timer field/handler names were retained to avoid unnecessary designer churn; their current responsibilities are listed above. No new settings or configuration changes are required.

For example, at 07:00 with the next schedule starting at 08:00, no earlier pause deadline, and no pending power failure, the scheduler waits one hour. The heartbeat remains stopped during that hour. If scheduling and automatic pause are both disabled, continuous active operation needs only the heartbeat; there is no schedule-poll timer running in the background. When stopped with no failed power release outstanding, all these recurring activity timers are idle (apart from an already-running short animation or initial splash).

### Boundary calculation and timing semantics

- The scheduler considers enabled windows on active starting days, including an overnight window that started the previous day. Start is inclusive and end is exclusive, as before.
- It skips internal endpoints of overlapping or adjoining windows when the combined active/inactive state does not change. There is no unnecessary deactivate/reactivate cycle at an overlap boundary.
- A two-week future lookahead handles weekly recurrence even if a selected window is completely skipped by a daylight-saving spring-forward gap.
- Local boundary candidates are converted to UTC. Ambiguous fall-back times include both possible occurrences; invalid spring-forward boundaries advance to the first valid local instant. UTC-offset transitions are also considered, because moving the clock backward can change membership even when no configured endpoint occurs at that instant.
- Time-zone offset searches are bounded calculations performed when computing a deadline, not an hourly polling timer or a background worker.
- Automatic pause still uses its existing absolute UTC deadline. Unchanged settings application preserves that deadline. The earlier of pause and schedule transition determines the next scheduler callback.
- Delays round upward to milliseconds and clamp to the WinForms timer's valid range. Early callbacks rearm for the remaining delay. Late callbacks inspect the current state rather than replaying every missed event.
- A delayed callback or suspension can still miss an entire short window. This change does not create a wake timer, make WinForms real-time, or inject a burst of catch-up keystrokes.

### Clock, time-zone, resume, and cleanup

The form subscribes to Windows system time changes, resume notifications, and general/locale preference changes that may include time-zone changes. Notifications are marshaled to the UI thread using `BeginInvoke`; recalculation clears the cached local time-zone data and evaluates current schedule/deadline state.

On resume, an active optional power request is reasserted without duplicating F24 activation if the application was already active. An expired pause deadline disables the application before sending further input. Power retries also recalculate after a system-time/resume notification.

Subscriptions are removed when the form handle is destroyed and during disposal, and restored if its handle is recreated. Queued callbacks check shutdown state. All Windows execution-state requests remain on the UI thread, preserving their thread-associated ownership.

### Verification results

- Added a failing regression check first to establish that the old implementation lacked next-boundary calculation.
- Debug and Release builds passed with **0 warnings / 0 errors**.
- **174 regression checks passed in each configuration**, including previous keyboard-method, settings, resource, and power-option coverage.
- New checks cover same-day and overnight boundaries, exact endpoints, weekly recurrence, overlapping/adjoining windows, inactive weekdays, pause precedence, and safe timer-delay rounding/clamping.
- Deterministic custom-time-zone checks cover spring-forward gaps (including a fully skipped weekly window), fall-back repeated windows, and the rollback instant itself.
- Timer/state tests cover waiting an hour rather than polling, early and delayed callbacks, start/stop of the heartbeat at schedule entry/exit, clock jumps in both directions, time-zone recalculation, resume reassertion, automatic pause/save/release, retry delays capped at 60 seconds, and retry cancellation.
- The 600-conversion icon stress check remained stable: **USER 14 → 14; GDI 18 → 18**. Earlier resource baseline/count values in this document are historical runs, not a growth measurement between versions.
- Native keyboard and power APIs are mocked, clock/time-zone values are controlled in the state tests, and persistence during automatic-pause tests is overridden. No real KeepAwake settings, keyboard input, power requests, or system time-zone/clock settings were changed.
- Actual Windows notification delivery, UI-thread marshaling/handle recreation, sleep/resume behavior, and foreground input delivery remain desktop integration checks. CPU/battery savings have not been benchmarked; the verified optimization is removal of continuous one-second activity polling and idle heartbeat callbacks.
