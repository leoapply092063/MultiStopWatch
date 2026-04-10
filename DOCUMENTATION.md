# StopWatchVisualStudio — Program Reference

## Stack and entry

- **Runtime:** .NET (`net10.0-windows`), **UI:** WPF (`UseWPF`), **Output:** `WinExe` (single main window).
- **Entry:** `App.xaml` → `StartupUri="MainWindow.xaml"`. `App.xaml` merges `ScrollBarTheme.xaml` into application resources.
- **Icon:** `Assets/StopWatchApp.ico` (referenced as a project `Resource`).

## Window behavior

| Property | Value | Effect |
|----------|--------|--------|
| `WindowStyle` | `None` | No system title bar; custom chrome in XAML. |
| `AllowsTransparency` | `True` | Per-pixel alpha; outer `Window` background is transparent. |
| `Opacity` | `0.5` | Entire window (including content) rendered at 50% opacity. |
| `Topmost` | `True` | Stays above normal windows. |
| `ResizeMode` | `CanResize` | User can resize; see **Resize** below. |
| `ShowInTaskbar` | `True` | Taskbar button present. |
| `Title` | `MainWindow` | Window caption (minimal visible effect without system chrome). |

**Title bar:** Top strip uses `TitleBar_MouseDown`: left-drag calls `DragMove()`; double-click toggles maximize/restore (same as maximize button).

**Chrome buttons:** Segoe MDL2 Assets glyphs (`\uE921` minimize, `\uE922` maximize, `\uE923` restore when maximized, `\uE8BB` close). Hover uses `#E81123`. `UpdateMaximizeButtonState()` syncs glyph and tooltip with `WindowState`.

**Closing:** `OnClosing` saves persistence state (see **Data on disk**).

## Tabs

Two tabs — **Stopwatch** and **Timer** — implemented as mutually exclusive visibility of `StopwatchView` / `TimerView`. `SetActiveTab` toggles visibility and sets tab button backgrounds: black at alpha `0xA0` (active) vs `0x80` (inactive).

## Stopwatch mode

**Model:** `ObservableCollection<StopwatchItem>`, bound to `StopwatchItemsControl`.

**Per stopwatch:**

- **Title:** Editable `TextBox`, max 40 characters, two-way binding to `Title`. Persisted on `LostFocus` and on other state changes.
- **Display:** `HH:MM:SS.cc` — hours (unbounded total hours via `(int)time.TotalHours`), minutes/seconds two digits, **centiseconds** (`Milliseconds / 10`, two digits) — not full milliseconds.
- **Controls:** Start/Pause (label toggles), Reset, Lap. Remove (✕) deletes that card.
- **Laps:** Only while running. Each lap: `Lap {n}: {same format as display}`. Stored as strings in `ObservableCollection<string>`, max height 120px with scroll.

**Timing:** One shared `DispatcherTimer` at **10 ms** for all running stopwatches. `StopwatchItem.Tick(now)` uses `DateTime.Now` when running: `_elapsedTime = now - _startTime`. Timer runs only when at least one stopwatch is running (`UpdateStopwatchTimerState`).

**Reorder:** Cards support drag-and-drop reorder within the list (`DragDrop.DoDragDrop` with `StopwatchItem`). Drop position depends on vertical drop point relative to card center (insert before/after). Drag starts only from non-interactive card areas (`IsInteractiveStopwatchChild` excludes `ButtonBase`, `TextBoxBase`, `ScrollBar`, `Thumb`).

**Defaults:** New stopwatch title `Stopwatch {n}`; `_nextStopwatchNumber` increments after each add.

## Timer mode (countdown)

**Model:** `ObservableCollection<TimerItem>`, bound to `TimerItemsControl`.

**Per timer:**

- **Title:** Same pattern as stopwatch (`Timer {n}` default, max 40 chars).
- **Display:** `HH:MM:SS` — **no** sub-second fractions (`includeMilliseconds: false`).
- **Input:** Three fields — hours, minutes, seconds — digit-only (`PreviewTextInput` + `NonDigitRegex`). Focus selects all (`GotFocus` / `MouseUp`). While running, inputs are disabled (`IsInputEnabled` → `IsEnabled` on boxes).
- **Start:** Parses `HoursText` / `MinutesText` / `SecondsText` as integers. Valid ranges: hours **0–99**, minutes **0–59**, seconds **0–59**. Parsed duration must be **> 0** or `ToggleStartPause` returns false and a message box shows *"Please enter a valid time."*
- **Pause:** Freezes remaining time; syncs H/M/S fields from `_remainingTime` (`SyncInputFromRemaining`).
- **Reset:** Stops, clears to zero, updates fields.
- **Remove:** ✕ removes the timer (two click handlers in code call the same removal path).

**Timing:** Separate `DispatcherTimer` at **10 ms**. Countdown uses **UTC**: `_targetEndUtc` set on start; `GetCurrentRemaining` is `_targetEndUtc - nowUtc`. When remaining reaches zero: stop, sync inputs, show one `MessageBox` per finished timer (`"{title} finished!"`), play `SystemSounds.Asterisk`, then save if needed. Timer loop runs only while any timer is running.

## Persistence

**Path:** `%LocalApplicationData%\StopWatchApp\stopwatches-state.json` (constant `StopwatchStateFilePath`).

**Format:** JSON (`System.Text.Json`), indented. Root `StopwatchPersistenceState`:

| Field | Role |
|-------|------|
| `SavedAtUtc` | UTC timestamp of last save. |
| `NextStopwatchNumber` / `NextTimerNumber` | Monotonic counters for default titles. |
| `Stopwatches` | List of `StopwatchPersistenceItem`. |
| `Timers` | List of `TimerPersistenceItem`. |

**Stopwatch item:** `Title`, `IsRunning`, `ElapsedMilliseconds` (double), `Laps` (list of strings).

**Timer item:** `Title`, `IsRunning`, `RemainingMilliseconds` (double).

**Load (`TryLoadStopwatchState`):** If file missing or deserialize fails → returns false; UI then adds one default stopwatch and one default timer. On success: clears both collections, computes `elapsedWhileClosed = nowUtc - SavedAtUtc` (clamped if clock skew). For each **running** stopwatch, adds that delta to elapsed. For each **running** timer, subtracts delta from remaining; if ≤ 0, sets 0 and not running. `SavedAtUtc` normalization handles `Unspecified`/`Local`/`Utc`. Counters restored with `Math.Max(..., 1)`.

**Save triggers:** Add/remove/reset/lap/title blur; start/pause/stop operations; reorder after drop; **throttled** during ticks: at most once per **second** while timers/stopwatches run (`SaveStopwatchStateIfDue`). Full save on window close. Failed I/O is swallowed (empty catch).

## Resize (borderless window)

Resize uses **Win32** `SendMessage` with `WM_SYSCOMMAND` and `SC_SIZE | direction` (`WMSZ_*` constants). `ResizeWindow` calls `ReleaseCapture()` then sends message to `WindowInteropHelper(this).Handle`. Invisible hit-target `Border` elements along edges and corners invoke this (cursors `SizeNS`, `SizeWE`, `SizeNWSE`, `SizeNESW` as appropriate).

## UI resources

- **Window-level styles:** Default `Button` (rounded corners, dark translucent background, white text) and `TextBox` (centered text) in `MainWindow.xaml` `Window.Resources`.
- **Scroll bars:** `ScrollBarTheme.xaml` overrides vertical `ScrollBar` template (dark track, gray thumb, 14px width). Horizontal orientation resets to default template (horizontal scroll is disabled in main lists).

## Code layout

- **All application logic** for the main UI lives in `MainWindow.xaml.cs`: event handlers, timers, DnD, resize, persistence DTOs, and nested classes `StopwatchItem`, `TimerItem`, `StopwatchPersistenceState`, `StopwatchPersistenceItem`, `TimerPersistenceItem`.
- **`FormatTime`** is a private static method on `MainWindow`; both item types use it via closure scope (nested classes access outer private members in C#).

## Known implementation details

- **Timer remove:** `TimerRemoveButton_Click` and `TimerRemovedButton_Click` are duplicate paths; XAML wires ✕ to `TimerRemovedButton_Click`.
- **`TimerTitleTExtBox_LostFocus`:** Typo-named handler delegates to `TimerTitleTextBox_LostFocus` (behavior unchanged).
