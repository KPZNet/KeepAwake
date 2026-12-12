param([string]$Configuration = 'Release')
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class KeepAwakeResourceProbe {
    [DllImport("user32.dll")]
    public static extern int GetGuiResources(IntPtr process, uint flags);
}
'@
$assembly = [Reflection.Assembly]::LoadFrom((Join-Path $PSScriptRoot "KSaver\bin\$Configuration\KeepAwake.exe"))
$script:resourceAssembly = Join-Path $PSScriptRoot "KSaver\bin\$Configuration\System.Resources.Extensions.dll"
[AppDomain]::CurrentDomain.add_AssemblyResolve([ResolveEventHandler]{
    param($sender, $eventArgs)
    if ($eventArgs.Name.StartsWith('System.Resources.Extensions,')) {
        return [Reflection.Assembly]::LoadFrom($script:resourceAssembly)
    }
    return $null
})
$compiler = New-Object System.CodeDom.Compiler.CompilerParameters
$compiler.GenerateInMemory = $true
[void]$compiler.ReferencedAssemblies.Add($assembly.Location)
[void]$compiler.ReferencedAssemblies.Add('System.dll')
[void]$compiler.ReferencedAssemblies.Add('System.Windows.Forms.dll')
[void]$compiler.ReferencedAssemblies.Add('System.Drawing.dll')
Add-Type -CompilerParameters $compiler -TypeDefinition @'
public class KeepAwakePowerStub : KSaver.KeepAwakeMainForm {
    public uint Result;
    public int Calls;
    public int FireCalls;
    public uint LastFlags;
    public bool UseClock;
    public System.DateTime Now;
    public System.TimeZoneInfo Zone;
    public int Saves;
    protected override System.DateTime UtcNow { get { return UseClock ? Now : base.UtcNow; } }
    protected override System.TimeZoneInfo ScheduleTimeZone { get { return Zone ?? base.ScheduleTimeZone; } }
    protected override void SaveSettings() { Saves++; }
    protected override uint SetPowerExecutionState(uint flags) {
        Calls++;
        LastFlags = flags;
        return Result;
    }
    protected override void Fire(byte key, byte scan) {
        FireCalls++;
    }
}
public class KeepAwakeKeyboardStub : KSaver.KeepAwakeMainForm {
    public uint Result;
    public int Calls;
    public int LastLength;
    public uint LastFlags;
    public ushort LastKey;
    public int LegacyCalls;
    public byte LegacyKey;
    public byte LegacyScan;
    public uint FirstLegacyFlags;
    public uint LastLegacyFlags;
    protected override void SendLegacyKeyboardEvent(byte key, byte scan, uint flags) {
        if (LegacyCalls == 0) FirstLegacyFlags = flags;
        LegacyCalls++;
        LegacyKey = key;
        LegacyScan = scan;
        LastLegacyFlags = flags;
    }
    protected override uint SendKeyboardInputs(Input[] inputs) {
        Calls++;
        LastLength = inputs.Length;
        LastFlags = inputs[0].Data.Keyboard.Flags;
        LastKey = inputs[0].Data.Keyboard.VirtualKey;
        return inputs.Length == 1 ? 1U : Result;
    }
}
'@
$type = $assembly.GetType('KSaver.KeepAwakeMainForm')
$flags = [Reflection.BindingFlags]'Instance,Static,NonPublic,Public'
$inputMethodType = $assembly.GetType('KSaver.KeyboardInputMethod')
$sendInputMethod = [Enum]::ToObject($inputMethodType, 0)
$legacyMethod = [Enum]::ToObject($inputMethodType, 1)
$noneMethod = [Enum]::ToObject($inputMethodType, 2)
$logCategoriesType = $assembly.GetType('KSaver.LogCategories')
$uiAndPowerLogCategories = [Enum]::ToObject($logCategoriesType, 18)
$allLogCategories = [Enum]::ToObject($logCategoriesType, 63)
$invalidLogCategories = [Enum]::ToObject($logCategoriesType, 64)
$main = [Runtime.Serialization.FormatterServices]::GetUninitializedObject($type)
[GC]::SuppressFinalize($main)
$script:checks = 0
function Assert($Condition, [string]$Message) {
    if (-not $Condition) { throw $Message }
    $script:checks++
}
function Invoke-Main([string]$Name, [object[]]$Values = @()) {
    $type.GetMethod($Name, $flags).Invoke($main, $Values)
}
function Set-Field([string]$Name, $Value) {
    $type.GetField($Name, $flags).SetValue($main, $Value)
}
function Get-Field([string]$Name) {
    $type.GetField($Name, $flags).GetValue($main)
}
function Assert-Invalid([object[]]$Values) {
    try { Invoke-Main 'ValidateSettings' $Values; throw 'Expected validation failure' }
    catch {
        Assert ($_.Exception.GetBaseException() -is [ArgumentException]) 'Expected ArgumentException'
    }
}
Assert ($null -ne $type.GetMethod('GetNextScheduleBoundaryUtc', $flags)) 'Scheduler must calculate the next boundary instead of polling'
$events = @(Invoke-Main 'CreateKeyboardInputs' @([byte]0x87, [byte]0))
Assert ($events.Count -eq 2) 'SendInput must receive one press/release pair'
Assert ($events[0].Type -eq 1 -and $events[1].Type -eq 1) 'Both events must be keyboard input, not mouse input'
Assert ($events[0].Data.Keyboard.VirtualKey -eq 0x87 -and $events[1].Data.Keyboard.VirtualKey -eq 0x87) 'Both events must target F24'
Assert ($events[0].Data.Keyboard.ScanCode -eq 0 -and $events[1].Data.Keyboard.ScanCode -eq 0) 'F24 must use virtual-key input'
Assert ($events[0].Data.Keyboard.Flags -eq 0) 'F24 down must not use extended-key or scan-code flags'
Assert ($events[1].Data.Keyboard.Flags -eq 2) 'F24 release must use KEYEVENTF_KEYUP only'
Assert ($events[0].Data.Keyboard.Time -eq 0 -and $events[0].Data.Keyboard.ExtraInfo -eq [UIntPtr]::Zero) 'Input must use default timestamp and extra info'
$expectedInputSize = if ([IntPtr]::Size -eq 4) { 28 } else { 40 }
$expectedUnionOffset = if ([IntPtr]::Size -eq 4) { 4 } else { 8 }
Assert ([Runtime.InteropServices.Marshal]::SizeOf($events[0]) -eq $expectedInputSize) 'INPUT must have native union size and pointer alignment'
Assert ([Runtime.InteropServices.Marshal]::OffsetOf($events[0].GetType(), 'Data').ToInt32() -eq $expectedUnionOffset) 'INPUT union must begin at native offset'
Assert ([Runtime.InteropServices.Marshal]::OffsetOf($events[0].Data.GetType(), 'Keyboard').ToInt32() -eq 0) 'KEYBDINPUT must begin at union offset zero'
$schedule = [Activator]::CreateInstance($assembly.GetType('KSaver.stSchedule'))
$schedule.ActiveMonday = 1
Set-Field 'AppSchedule' $schedule
$from = [datetime]'2000-01-01T22:00:00'
$to = [datetime]'2000-01-01T06:00:00'
Assert (Invoke-Main 'NowInBetween' @($from, $to, [datetime]'2026-12-07T22:00:00')) 'Overnight start must be inclusive'
Assert (Invoke-Main 'NowInBetween' @($from, $to, [datetime]'2026-12-07T23:00:00')) 'Monday evening must be active'
Assert (Invoke-Main 'NowInBetween' @($from, $to, [datetime]'2026-12-08T01:00:00')) 'Tuesday morning must belong to Monday'
Assert (-not (Invoke-Main 'NowInBetween' @($from, $to, [datetime]'2026-12-08T06:00:00'))) 'End must be exclusive'
Assert (-not (Invoke-Main 'NowInBetween' @($from, $to, [datetime]'2026-12-08T23:00:00'))) 'Inactive starting day must not activate'
Assert (-not (Invoke-Main 'NowInBetween' @($from, $from, [datetime]'2026-12-07T22:00:00'))) 'Equal bounds must be empty'
$from = [datetime]'2000-01-01T08:00:00'
$to = [datetime]'2000-01-01T09:00:00'
Assert (Invoke-Main 'NowInBetween' @($from, $to, [datetime]'2026-12-07T08:00:00')) 'Same-day start must be inclusive'
Assert (-not (Invoke-Main 'NowInBetween' @($from, $to, [datetime]'2026-12-07T09:00:00'))) 'Same-day end must be exclusive'
Assert (-not (Invoke-Main 'NowInBetween' @($from, $to, [datetime]'2026-12-08T08:30:00'))) 'Inactive weekday must not activate'
$schedule.UseScheduleOne = 1
$schedule.ScheduleOneFrom = $from
$schedule.ScheduleOneTo = $to
Set-Field 'AppSchedule' $schedule
Assert (Invoke-Main 'InSchedule' @([datetime]'2026-12-07T08:30:00')) 'Enabled schedule must match'
$schedule.UseScheduleOne = 0
Set-Field 'AppSchedule' $schedule
Assert (-not (Invoke-Main 'InSchedule' @([datetime]'2026-12-07T08:30:00'))) 'Disabled schedule must not match'
Invoke-Main 'ValidateSettings' @([uint16]1, [uint16]1, [uint16]1, [uint16]100, [uint16]1, $schedule)
Assert-Invalid @([uint16]0, [uint16]1, [uint16]1, [uint16]2, [uint16]0, $schedule)
Assert-Invalid @([uint16]3, [uint16]1, [uint16]1, [uint16]0, [uint16]0, $schedule)
Assert-Invalid @([uint16]101, [uint16]1, [uint16]1, [uint16]2, [uint16]0, $schedule)
Assert-Invalid @([uint16]3, [uint16]1, [uint16]1, [uint16]597, [uint16]0, $schedule)
Assert-Invalid @([uint16]3, [uint16]2, [uint16]1, [uint16]2, [uint16]0, $schedule)
$schedule.UseScheduleOne = 1
$schedule.ScheduleOneTo = $from
Assert-Invalid @([uint16]3, [uint16]1, [uint16]1, [uint16]2, [uint16]1, $schedule)
$schedule.UseScheduleOne = 0
Set-Field 'AppSchedule' $schedule
function Utc([string]$Text) {
    [datetime]::SpecifyKind([datetime]::Parse($Text, [Globalization.CultureInfo]::InvariantCulture), [DateTimeKind]::Utc)
}
function Assert-Boundary([string]$Now, [string]$Expected, [TimeZoneInfo]$Zone = [TimeZoneInfo]::Utc) {
    $actual = Invoke-Main 'GetNextScheduleBoundaryUtc' @((Utc $Now), $Zone)
    if ($Expected) {
        Assert ($actual -eq (Utc $Expected)) "Next boundary at $Now must be $Expected, got $actual"
    } else {
        Assert ($null -eq $actual) "No boundary expected at $Now, got $actual"
    }
}
$boundarySchedule = [Activator]::CreateInstance($assembly.GetType('KSaver.stSchedule'))
$boundarySchedule.ActiveMonday = 1
$boundarySchedule.UseScheduleOne = 1
$boundarySchedule.ScheduleOneFrom = [datetime]'2000-01-01T08:00:00'
$boundarySchedule.ScheduleOneTo = [datetime]'2000-01-01T09:00:00'
Set-Field 'AppEnabled' ([uint16]1)
Set-Field 'AppUseSchedule' ([uint16]1)
Set-Field 'AppSchedule' $boundarySchedule
Assert-Boundary '2026-12-07T07:00:00' '2026-12-07T08:00:00'
Assert-Boundary '2026-12-07T08:00:00' '2026-12-07T09:00:00'
Assert-Boundary '2026-12-07T09:00:00' '2026-12-14T08:00:00'
$boundarySchedule.UseScheduleTwo = 1
$boundarySchedule.ScheduleTwoFrom = [datetime]'2000-01-01T08:30:00'
$boundarySchedule.ScheduleTwoTo = [datetime]'2000-01-01T10:00:00'
Set-Field 'AppSchedule' $boundarySchedule
Assert-Boundary '2026-12-07T08:15:00' '2026-12-07T10:00:00'
$boundarySchedule.ScheduleTwoFrom = [datetime]'2000-01-01T09:00:00'
Set-Field 'AppSchedule' $boundarySchedule
Assert-Boundary '2026-12-07T08:15:00' '2026-12-07T10:00:00'
$boundarySchedule.UseScheduleTwo = 0
$boundarySchedule.ScheduleOneFrom = [datetime]'2000-01-01T22:00:00'
$boundarySchedule.ScheduleOneTo = [datetime]'2000-01-01T06:00:00'
Set-Field 'AppSchedule' $boundarySchedule
Assert-Boundary '2026-12-07T23:00:00' '2026-12-08T06:00:00'
Assert-Boundary '2026-12-08T01:00:00' '2026-12-08T06:00:00'
Assert-Boundary '2026-12-08T06:00:00' '2026-12-14T22:00:00'
$boundarySchedule.ScheduleOneTo = $boundarySchedule.ScheduleOneFrom
Set-Field 'AppSchedule' $boundarySchedule
Assert-Boundary '2026-12-07T23:00:00' ''
$boundarySchedule.ActiveMonday = 0
$boundarySchedule.ActiveSunday = 1
$boundarySchedule.ScheduleOneFrom = [datetime]'2000-01-01T02:30:00'
$boundarySchedule.ScheduleOneTo = [datetime]'2000-01-01T03:30:00'
Set-Field 'AppSchedule' $boundarySchedule
$dstStart = [TimeZoneInfo+TransitionTime]::CreateFloatingDateRule([datetime]::new(1, 1, 1, 2, 0, 0), 3, 2, [DayOfWeek]::Sunday)
$dstEnd = [TimeZoneInfo+TransitionTime]::CreateFloatingDateRule([datetime]::new(1, 1, 1, 2, 0, 0), 11, 1, [DayOfWeek]::Sunday)
$rule = [TimeZoneInfo+AdjustmentRule]::CreateAdjustmentRule([datetime]'2026-01-01', [datetime]'2026-12-31', [TimeSpan]::FromHours(1), $dstStart, $dstEnd)
$dstZone = [TimeZoneInfo]::CreateCustomTimeZone('KeepAwake.Tests.Dst', [TimeSpan]::FromHours(-5), 'Test', 'Test standard', 'Test daylight', @($rule))
Assert-Boundary '2026-03-08T06:30:00' '2026-03-08T07:00:00' $dstZone
Assert-Boundary '2026-03-08T07:00:00' '2026-03-08T07:30:00' $dstZone
$boundarySchedule.ScheduleOneFrom = [datetime]'2000-01-01T02:15:00'
$boundarySchedule.ScheduleOneTo = [datetime]'2000-01-01T02:45:00'
Set-Field 'AppSchedule' $boundarySchedule
Assert-Boundary '2026-03-02T12:00:00' '2026-03-15T06:15:00' $dstZone
$boundarySchedule.ScheduleOneFrom = [datetime]'2000-01-01T01:30:00'
$boundarySchedule.ScheduleOneTo = [datetime]'2000-01-01T02:30:00'
Set-Field 'AppSchedule' $boundarySchedule
Assert-Boundary '2026-11-01T05:45:00' '2026-11-01T06:00:00' $dstZone
Assert-Boundary '2026-11-01T06:00:00' '2026-11-01T06:30:00' $dstZone
Assert-Boundary '2026-11-01T06:30:00' '2026-11-01T07:30:00' $dstZone
$boundarySchedule.ScheduleOneFrom = [datetime]'2000-01-01T01:15:00'
$boundarySchedule.ScheduleOneTo = [datetime]'2000-01-01T01:45:00'
Set-Field 'AppSchedule' $boundarySchedule
Assert-Boundary '2026-11-01T05:00:00' '2026-11-01T05:15:00' $dstZone
Assert-Boundary '2026-11-01T05:45:00' '2026-11-01T06:15:00' $dstZone
$boundarySchedule.ActiveSunday = 0
Set-Field 'AppSchedule' $boundarySchedule
Assert-Boundary '2026-12-07T07:00:00' ''
$boundarySchedule.ActiveMonday = 1
$boundarySchedule.ScheduleOneFrom = [datetime]'2000-01-01T08:00:00'
$boundarySchedule.ScheduleOneTo = [datetime]'2000-01-01T09:00:00'
Set-Field 'AppSchedule' $boundarySchedule
$now = Utc '2026-12-07T07:00:00'
Set-Field 'pauseDeadlineUtc' (Utc '2026-12-07T07:15:00')
Assert ((Invoke-Main 'GetNextActivityEventUtc' @($now, [TimeZoneInfo]::Utc)) -eq (Utc '2026-12-07T07:15:00')) 'Pause deadline must preempt later schedule boundary'
Set-Field 'pauseDeadlineUtc' (Utc '2026-12-07T10:00:00')
Assert ((Invoke-Main 'GetNextActivityEventUtc' @($now, [TimeZoneInfo]::Utc)) -eq (Utc '2026-12-07T08:00:00')) 'Schedule boundary must preempt later pause'
Set-Field 'AppUseSchedule' ([uint16]0)
Assert-Boundary '2026-12-07T07:00:00' ''
Assert ((Invoke-Main 'GetNextActivityEventUtc' @($now, [TimeZoneInfo]::Utc)) -eq (Utc '2026-12-07T10:00:00')) 'Pause without scheduling must still arm one deadline'
Set-Field 'AppEnabled' ([uint16]0)
Assert ($null -eq (Invoke-Main 'GetNextActivityEventUtc' @($now, [TimeZoneInfo]::Utc))) 'Stopped app must have no activity timer deadline'
Assert ((Invoke-Main 'TimerDelayMilliseconds' @($now, $now.AddTicks(1))) -eq 1) 'Sub-millisecond delay must round up safely'
Assert ((Invoke-Main 'TimerDelayMilliseconds' @($now, $now.AddTicks(2500001))) -eq 251) 'Fractional millisecond delay must not fire early'
Assert ((Invoke-Main 'TimerDelayMilliseconds' @($now, $now.AddDays(100))) -eq [int]::MaxValue) 'Long delay must clamp to timer limit'
Assert ((Invoke-Main 'TimerDelayMilliseconds' @($now, $now.AddSeconds(-1))) -eq 1) 'Past deadlines must not produce invalid intervals'
Set-Field 'pauseDeadlineUtc' $null
Set-Field 'AppSchedule' $schedule
$registryPath = 'Software\KeepAwake.Tests.' + [guid]::NewGuid().ToString('N')
$key = [Microsoft.Win32.Registry]::CurrentUser.CreateSubKey($registryPath)
$oldCulture = [Threading.Thread]::CurrentThread.CurrentCulture
try {
    foreach ($value in @(-1, 0, 101, 65536)) {
        $key.SetValue('Number', [int]$value, [Microsoft.Win32.RegistryValueKind]::DWord)
        Assert ((Invoke-Main 'ReadNumber' @($key, 'Number', [uint16]3, 1, 100)) -eq 3) "Invalid number $value must fall back"
    }
    $key.SetValue('Number', '7', [Microsoft.Win32.RegistryValueKind]::String)
    Assert ((Invoke-Main 'ReadNumber' @($key, 'Number', [uint16]3, 1, 100)) -eq 3) 'Wrong-kind number must fall back'
    $key.SetValue('Number', 100, [Microsoft.Win32.RegistryValueKind]::DWord)
    Assert ((Invoke-Main 'ReadNumber' @($key, 'Number', [uint16]3, 1, 100)) -eq 100) 'Valid upper bound must load'
    Assert ((Invoke-Main 'ReadNumber' @($key, 'Missing', [uint16]3, 1, 100)) -eq 3) 'Missing number must fall back'
    Assert ((Invoke-Main 'ReadNumber' @($key, 'UsePowerManagement', [uint16]0, 0, 1)) -eq 0) 'Missing power preference must default off'
    foreach ($value in @(0, 1, 2, -1)) {
        $key.SetValue('UsePowerManagement', $value, [Microsoft.Win32.RegistryValueKind]::DWord)
        $expected = if ($value -eq 1) { 1 } else { 0 }
        Assert ((Invoke-Main 'ReadNumber' @($key, 'UsePowerManagement', [uint16]0, 0, 1)) -eq $expected) 'Power preference must load only validated zero/one values'
    }
    $key.SetValue('UsePowerManagement', '1', [Microsoft.Win32.RegistryValueKind]::String)
    Assert ((Invoke-Main 'ReadNumber' @($key, 'UsePowerManagement', [uint16]0, 0, 1)) -eq 0) 'Wrong-kind power preference must default off'
    Assert ((Invoke-Main 'ReadNumber' @($key, 'KeyboardInputMethod', [uint16]0, 0, 2)) -eq 0) 'Missing input method must default to SendInput'
    foreach ($value in @(0, 1, 2, 3, -1)) {
        $key.SetValue('KeyboardInputMethod', $value, [Microsoft.Win32.RegistryValueKind]::DWord)
        $expected = if ($value -ge 0 -and $value -le 2) { $value } else { 0 }
        Assert ((Invoke-Main 'ReadNumber' @($key, 'KeyboardInputMethod', [uint16]0, 0, 2)) -eq $expected) 'Only supported saved input methods must load'
    }
    $key.SetValue('KeyboardInputMethod', '1', [Microsoft.Win32.RegistryValueKind]::String)
    Assert ((Invoke-Main 'ReadNumber' @($key, 'KeyboardInputMethod', [uint16]0, 0, 2)) -eq 0) 'Wrong-kind input method must default to SendInput'
    Assert ((Invoke-Main 'ReadNumber' @($key, 'LoggingCategories', [uint16]63, 0, 63)) -eq 63) 'Missing logging categories must default to all'
    foreach ($value in @(0, 18, 63, 64, -1)) {
        $key.SetValue('LoggingCategories', $value, [Microsoft.Win32.RegistryValueKind]::DWord)
        $expected = if ($value -ge 0 -and $value -le 63) { $value } else { 63 }
        Assert ((Invoke-Main 'ReadNumber' @($key, 'LoggingCategories', [uint16]63, 0, 63)) -eq $expected) 'Only supported logging category masks must load'
    }
    $key.SetValue('LoggingCategories', '18', [Microsoft.Win32.RegistryValueKind]::String)
    Assert ((Invoke-Main 'ReadNumber' @($key, 'LoggingCategories', [uint16]63, 0, 63)) -eq 63) 'Wrong-kind logging categories must default to all'
    foreach ($culture in @('en-US', 'en-GB', 'de-DE', 'ja-JP')) {
        [Threading.Thread]::CurrentThread.CurrentCulture = [Globalization.CultureInfo]::GetCultureInfo($culture)
        $key.SetValue('Time', '22:31:42', [Microsoft.Win32.RegistryValueKind]::String)
        $result = Invoke-Main 'ReadTime' @($key, 'Time', $from)
        Assert ($result -eq [datetime]::new(2000, 1, 1, 22, 31, 42)) "Invariant time must load under $culture"
    }
    [Threading.Thread]::CurrentThread.CurrentCulture = [Globalization.CultureInfo]::GetCultureInfo('en-GB')
    $key.SetValue('Time', '12/25/2026 8:15:00 AM', [Microsoft.Win32.RegistryValueKind]::String)
    Assert ((Invoke-Main 'ReadTime' @($key, 'Time', $from)) -eq [datetime]::new(2000, 1, 1, 8, 15, 0)) 'Legacy US time must migrate under en-GB'
    $key.SetValue('Time', 'not a date', [Microsoft.Win32.RegistryValueKind]::String)
    Assert ((Invoke-Main 'ReadTime' @($key, 'Time', $from)) -eq $from) 'Malformed time must fall back'
    $key.SetValue('Time', 8, [Microsoft.Win32.RegistryValueKind]::DWord)
    Assert ((Invoke-Main 'ReadTime' @($key, 'Time', $from)) -eq $from) 'Wrong-kind time must fall back'
} finally {
    [Threading.Thread]::CurrentThread.CurrentCulture = $oldCulture
    $key.Dispose()
    [Microsoft.Win32.Registry]::CurrentUser.DeleteSubKeyTree($registryPath)
}
Assert ((Invoke-Main 'NormalizeTime' @([datetime]::MinValue)).Year -eq 2000) 'Picker dates must be normalized'
try {
    Invoke-Main 'UpdateValues' @([uint16]3, [uint16]1, [uint16]1, [uint16]2, [uint16]0, $schedule, $false, [Enum]::ToObject($inputMethodType, 99), $true, $allLogCategories)
    throw 'Invalid input method should be rejected'
} catch {
    Assert ($_.Exception.GetBaseException() -is [ArgumentException]) 'Invalid input method must fail validation before applying or saving'
}
Assert ((Get-Field 'inputMethod') -eq $sendInputMethod) 'Invalid input method must not change current method'
$notifier = New-Object System.Windows.Forms.NotifyIcon
$fireTimer = New-Object System.Windows.Forms.Timer
$pauseTimer = New-Object System.Windows.Forms.Timer
$scheduleTimer = New-Object System.Windows.Forms.Timer
$flashTimer = New-Object System.Windows.Forms.Timer
$start = New-Object System.Windows.Forms.ToolStripMenuItem
$stop = New-Object System.Windows.Forms.ToolStripMenuItem
$original = [Drawing.SystemIcons]::Application.Clone()
$gray = Invoke-Main 'ConvertIconToGrayscale' @($original)
$invColor = Invoke-Main 'InvertIconColors' @($original)
$invGray = Invoke-Main 'InvertIconColors' @($gray)
try {
    Set-Field 'KTrayNotifier' $notifier
    Set-Field 'KeyStrokeTimer' $fireTimer
    Set-Field 'PauseAfterTimer' $pauseTimer
    Set-Field 'IconRefreshTimer' $scheduleTimer
    Set-Field 'flashTimer' $flashTimer
    Set-Field 'ntStart' $start
    Set-Field 'ntStop' $stop
    Set-Field 'colorIcon' $original
    Set-Field 'grayIcon' $gray
    Set-Field 'invertedColorIcon' $invColor
    Set-Field 'invertedGrayIcon' $invGray
    Set-Field 'AppEnabled' ([uint16]1)
    Set-Field 'AppUseSchedule' ([uint16]1)
    Set-Field 'AppFireRate' ([uint16]3)
    Set-Field 'AppPauseAfterOn' ([uint16]1)
    Set-Field 'AppPauseAfter' ([uint16]2)
    Invoke-Main 'Initialize'
    $deadline = Get-Field 'pauseDeadlineUtc'
    Assert ($null -ne $deadline) 'Enabling must establish a pause deadline'
    Invoke-Main 'Initialize'
    Assert ((Get-Field 'pauseDeadlineUtc') -eq $deadline) 'Repeated initialization must preserve deadline'
    Assert ($fireTimer.Interval -eq 180000) 'Fire interval must use checked minute conversion'
    Assert (-not $pauseTimer.Enabled) 'Retry timer must remain idle when no power request failed'
    Assert (-not $fireTimer.Enabled) 'Heartbeat timer must stop outside active schedules'
    Assert ($scheduleTimer.Enabled -and $scheduleTimer.Interval -gt 7190000) 'Pause must arm a single deadline timer rather than poll'
    $powerMain = [Runtime.Serialization.FormatterServices]::GetUninitializedObject([KeepAwakePowerStub])
    [GC]::SuppressFinalize($powerMain)
    $powerMain.Result = 1
    $powerMain.UseClock = $true
    $powerMain.Now = [datetime]::new(2026, 12, 7, 7, 0, 0, [DateTimeKind]::Utc)
    $powerMain.Zone = [TimeZoneInfo]::Utc
    foreach ($entry in @{
        KTrayNotifier = $notifier; flashTimer = $flashTimer; colorIcon = $original; grayIcon = $gray;
        invertedColorIcon = $invColor; invertedGrayIcon = $invGray;
        KeyStrokeTimer = $fireTimer; IconRefreshTimer = $scheduleTimer; PauseAfterTimer = $pauseTimer;
        ntStart = $start; ntStop = $stop; AppFireRate = [uint16]3;
        AppEnabled = [uint16]1; AppUseSchedule = [uint16]0
    }.GetEnumerator()) {
        $type.GetField($entry.Key, $flags).SetValue($powerMain, $entry.Value)
    }
    $refresh = $type.GetMethod('RefreshActivity', $flags)
    $refresh.Invoke($powerMain, @())
    Assert ($powerMain.Calls -eq 0 -and $powerMain.FireCalls -eq 1) 'Unchecked power feature must not block initial F24 activation'
    $type.GetField('usePowerManagement', $flags).SetValue($powerMain, $true)
    $refresh.Invoke($powerMain, @())
    Assert ($powerMain.Calls -eq 1 -and $powerMain.LastFlags -eq [uint32]2147483651) 'Checking while active must acquire system and display requirements'
    Assert ($powerMain.FireCalls -eq 1) 'Checking power feature must not duplicate F24 activation'
    $refresh.Invoke($powerMain, @())
    Assert ($powerMain.Calls -eq 1) 'Unchanged active power state must not repeat native calls'
    $type.GetField('usePowerManagement', $flags).SetValue($powerMain, $false)
    $refresh.Invoke($powerMain, @())
    Assert ($powerMain.Calls -eq 2 -and $powerMain.LastFlags -eq [uint32]2147483648) 'Unchecking while active must release the request'
    Assert ($powerMain.FireCalls -eq 1) 'Unchecking power feature must leave F24 activity unchanged'
    $type.GetField('usePowerManagement', $flags).SetValue($powerMain, $true)
    $refresh.Invoke($powerMain, @())
    $type.GetField('AppUseSchedule', $flags).SetValue($powerMain, [uint16]1)
    $refresh.Invoke($powerMain, @())
    Assert ($powerMain.Calls -eq 4 -and $powerMain.LastFlags -eq [uint32]2147483648) 'Schedule exit must release enabled power management'
    $type.GetField('AppUseSchedule', $flags).SetValue($powerMain, [uint16]0)
    $refresh.Invoke($powerMain, @())
    Assert ($powerMain.Calls -eq 5 -and $powerMain.FireCalls -eq 2) 'Schedule entry must reacquire power and fire once'
    $type.GetField('AppEnabled', $flags).SetValue($powerMain, [uint16]0)
    $refresh.Invoke($powerMain, @())
    Assert ($powerMain.Calls -eq 6 -and $powerMain.LastFlags -eq [uint32]2147483648) 'Disabling app must release enabled power management'
    $type.GetField('startupShown', $flags).SetValue($powerMain, $true)
    $powerMain.Result = 0
    $type.GetField('AppEnabled', $flags).SetValue($powerMain, [uint16]1)
    $refresh.Invoke($powerMain, @())
    Assert ($powerMain.Calls -eq 7 -and $powerMain.FireCalls -eq 3) 'Power acquisition failure must not suppress F24 activation'
    Assert ($pauseTimer.Enabled -and $pauseTimer.Interval -eq 5000) 'Failed request must arm a five-second retry, not one-second polling'
    $refresh.Invoke($powerMain, @())
    Assert ($powerMain.Calls -eq 7) 'Refresh before retry deadline must not call the power API again'
    $powerMain.Now = $powerMain.Now.AddSeconds(5)
    $refresh.Invoke($powerMain, @())
    Assert ($powerMain.Calls -eq 8 -and $powerMain.FireCalls -eq 3) 'Due power retry must not duplicate keystrokes'
    Assert ($pauseTimer.Interval -eq 10000) 'Repeated failure must back off to ten seconds'
    $powerMain.Result = 1
    $powerMain.Now = $powerMain.Now.AddSeconds(10)
    $refresh.Invoke($powerMain, @())
    Assert ($powerMain.Calls -eq 9 -and $type.GetField('powerRequestActive', $flags).GetValue($powerMain)) 'Successful retry must record acquired power request'
    $powerMain.Result = 0
    $type.GetField('usePowerManagement', $flags).SetValue($powerMain, $false)
    $refresh.Invoke($powerMain, @())
    Assert ($powerMain.Calls -eq 10 -and $type.GetField('powerRequestActive', $flags).GetValue($powerMain)) 'Failed release must keep state for retry'
    $powerMain.Result = 1
    $powerMain.Now = $powerMain.Now.AddSeconds(5)
    $refresh.Invoke($powerMain, @())
    Assert ($powerMain.Calls -eq 11 -and -not $type.GetField('powerRequestActive', $flags).GetValue($powerMain)) 'Unchecked feature must retry and finish release'
    $refresh.Invoke($powerMain, @())
    Assert ($powerMain.Calls -eq 11) 'Unchecked inactive power request must not call Windows again'
    Assert (-not $scheduleTimer.Enabled -and -not $pauseTimer.Enabled) 'Continuous activity without pause or failures must need no scheduler/retry callbacks'
    $scheduleTick = $type.GetMethod('IconRefreshTimer_Tick', $flags)
    $heartbeatTick = $type.GetMethod('KeyStrokeTimer_Tick', $flags)
    $systemChange = $type.GetMethod('RecalculateAfterSystemChange', $flags)
    $type.GetField('AppSchedule', $flags).SetValue($powerMain, $boundarySchedule)
    $type.GetField('AppUseSchedule', $flags).SetValue($powerMain, [uint16]1)
    $powerMain.Now = Utc '2026-12-07T07:00:00'
    $beforeScheduleFires = $powerMain.FireCalls
    $refresh.Invoke($powerMain, @())
    Assert (-not $fireTimer.Enabled -and $scheduleTimer.Interval -eq 3600000) 'Outside window must wait an hour for boundary instead of polling'
    $powerMain.Now = Utc '2026-12-07T07:30:00'
    $scheduleTick.Invoke($powerMain, @($null, [EventArgs]::Empty))
    Assert ($scheduleTimer.Enabled -and $scheduleTimer.Interval -eq 1800000 -and $powerMain.FireCalls -eq $beforeScheduleFires) 'Early boundary callback must rearm remaining delay without input'
    $powerMain.Now = Utc '2026-12-07T08:00:00'
    $scheduleTick.Invoke($powerMain, @($null, [EventArgs]::Empty))
    Assert ($fireTimer.Enabled -and $powerMain.FireCalls -eq $beforeScheduleFires + 1) 'Schedule entry must start heartbeat and fire exactly once'
    Assert ($scheduleTimer.Interval -eq 3600000) 'Entry must arm the end boundary, not a one-second refresh'
    $powerMain.Now = Utc '2026-12-07T08:03:00'
    $heartbeatTick.Invoke($powerMain, @($null, [EventArgs]::Empty))
    Assert ($powerMain.FireCalls -eq $beforeScheduleFires + 2) 'Normal heartbeat tick must fire once while active'
    $boundarySchedule.UseScheduleTwo = 1
    $boundarySchedule.ScheduleTwoFrom = [datetime]'2000-01-01T08:30:00'
    $boundarySchedule.ScheduleTwoTo = [datetime]'2000-01-01T10:00:00'
    $type.GetField('AppSchedule', $flags).SetValue($powerMain, $boundarySchedule)
    $powerMain.Now = Utc '2026-12-07T08:15:00'
    $refresh.Invoke($powerMain, @())
    Assert ($scheduleTimer.Interval -eq 6300000 -and $powerMain.FireCalls -eq $beforeScheduleFires + 2) 'Overlapping windows must skip internal boundaries without duplicate activation'
    $powerMain.Now = Utc '2026-12-07T10:05:00'
    $scheduleTick.Invoke($powerMain, @($null, [EventArgs]::Empty))
    Assert (-not $fireTimer.Enabled -and $powerMain.FireCalls -eq $beforeScheduleFires + 2) 'Delayed callback must evaluate current state, not replay stale boundaries'
    $powerMain.Now = Utc '2026-12-07T08:45:00'
    $systemChange.Invoke($powerMain, @($false))
    Assert ($fireTimer.Enabled -and $powerMain.FireCalls -eq $beforeScheduleFires + 3) 'Backward clock change must recalculate and reactivate current window'
    $powerMain.Now = Utc '2026-12-07T11:00:00'
    $systemChange.Invoke($powerMain, @($false))
    Assert (-not $fireTimer.Enabled) 'Forward clock change must leave expired windows immediately'
    $powerMain.Zone = [TimeZoneInfo]::CreateCustomTimeZone('KeepAwake.Tests.Plus2', [TimeSpan]::FromHours(2), 'Plus 2', 'Plus 2')
    $powerMain.Now = Utc '2026-12-07T06:30:00'
    $systemChange.Invoke($powerMain, @($false))
    Assert $fireTimer.Enabled 'Time-zone change must use new local schedule time'
    $powerMain.Zone = [TimeZoneInfo]::Utc
    $systemChange.Invoke($powerMain, @($false))
    Assert (-not $fireTimer.Enabled) 'Changing time zone back must deactivate an out-of-window state'
    $type.GetField('AppUseSchedule', $flags).SetValue($powerMain, [uint16]0)
    $type.GetField('usePowerManagement', $flags).SetValue($powerMain, $true)
    $refresh.Invoke($powerMain, @())
    $beforeResumeCalls = $powerMain.Calls
    $beforeResumeFires = $powerMain.FireCalls
    $systemChange.Invoke($powerMain, @($true))
    Assert ($powerMain.Calls -eq $beforeResumeCalls + 1 -and $powerMain.FireCalls -eq $beforeResumeFires) 'Resume must reassert active power request without duplicating F24 activation'
    $powerMain.Now = Utc '2026-12-07T07:00:00'
    $type.GetField('AppPauseAfterOn', $flags).SetValue($powerMain, [uint16]1)
    $type.GetField('AppPauseAfter', $flags).SetValue($powerMain, [uint16]2)
    $type.GetMethod('Initialize', $flags).Invoke($powerMain, @())
    Assert ($scheduleTimer.Interval -eq 7200000) 'Automatic pause must use a single two-hour deadline'
    $powerMain.Now = Utc '2026-12-07T09:00:00'
    $systemChange.Invoke($powerMain, @($false))
    Assert (-not $powerMain.IsEnabled -and -not $fireTimer.Enabled -and -not $scheduleTimer.Enabled -and -not $pauseTimer.Enabled) 'Expired pause after clock/resume recalculation must stop all idle timers'
    Assert ($powerMain.Saves -eq 1 -and -not $type.GetField('powerRequestActive', $flags).GetValue($powerMain)) 'Automatic pause must save disabled state and release power request'
    $type.GetField('AppEnabled', $flags).SetValue($powerMain, [uint16]1)
    $type.GetField('AppPauseAfterOn', $flags).SetValue($powerMain, [uint16]0)
    $powerMain.Result = 0
    $refresh.Invoke($powerMain, @())
    $retryTick = $type.GetMethod('PauseAfterTimer_Tick', $flags)
    foreach ($delay in @(5, 10, 20, 40, 60, 60)) {
        Assert ($pauseTimer.Enabled -and $pauseTimer.Interval -eq $delay * 1000) 'Retry backoff must cap at sixty seconds'
        $powerMain.Now = $type.GetField('powerRetryUtc', $flags).GetValue($powerMain)
        $retryTick.Invoke($powerMain, @($null, [EventArgs]::Empty))
    }
    $type.GetField('usePowerManagement', $flags).SetValue($powerMain, $false)
    $refresh.Invoke($powerMain, @())
    Assert (-not $pauseTimer.Enabled -and -not $scheduleTimer.Enabled) 'Cancelling a failed acquisition must cancel pending retry and leave no polling timer'
    $schedule.UseScheduleOne = 0
    $schedule.UseScheduleTwo = 0
    $schedule.UseScheduleThree = 0
    $schedule.UseScheduleFour = 0
    $type.GetMethod('UpdateValues', $flags).Invoke($powerMain, @([uint16]3, [uint16]1, [uint16]0, [uint16]2, [uint16]0, $schedule, $false, $noneMethod, $false, $uiAndPowerLogCategories))
    Assert ($type.GetField('inputMethod', $flags).GetValue($powerMain) -eq $noneMethod) 'UpdateValues must accept and retain the None input method'
    Assert (-not $fireTimer.Enabled) 'None must leave the keyboard heartbeat timer stopped'
    $logType = $assembly.GetType('KSaver.AppLog')
    $logEnabled = $logType.GetProperty('Enabled', $flags)
    $logCategoriesEnabled = $logType.GetProperty('EnabledCategories', $flags)
    Assert ($logEnabled.GetValue($null) -eq $false) 'Applying with logging unchecked must disable the logger'
    Assert ($type.GetField('loggingEnabled', $flags).GetValue($powerMain) -eq $false) 'Logging preference must be retained'
    Assert ($logCategoriesEnabled.GetValue($null) -eq $uiAndPowerLogCategories) 'Applying must update enabled logging categories'
    Assert ($type.GetField('loggingCategories', $flags).GetValue($powerMain) -eq $uiAndPowerLogCategories) 'Logging categories must be retained'
    $categoryEnabled = $logType.GetMethod('IsCategoryEnabled', $flags)
    Assert ($categoryEnabled.Invoke($null, @('UI')) -and $categoryEnabled.Invoke($null, @('Power'))) 'Selected categories must remain enabled'
    Assert (-not $categoryEnabled.Invoke($null, @('App')) -and -not $categoryEnabled.Invoke($null, @('Timer'))) 'Unselected categories must be filtered'
    try {
        $type.GetMethod('UpdateValues', $flags).Invoke($powerMain, @([uint16]3, [uint16]1, [uint16]0, [uint16]2, [uint16]0, $schedule, $false, $noneMethod, $true, $invalidLogCategories))
        throw 'Invalid logging categories should be rejected'
    } catch {
        Assert ($_.Exception.GetBaseException() -is [ArgumentException]) 'Invalid logging categories must fail validation before applying or saving'
    }
    Assert ($type.GetField('loggingCategories', $flags).GetValue($powerMain) -eq $uiAndPowerLogCategories) 'Invalid categories must not change current categories'
    $type.GetMethod('UpdateValues', $flags).Invoke($powerMain, @([uint16]3, [uint16]1, [uint16]0, [uint16]2, [uint16]0, $schedule, $false, $noneMethod, $true, $allLogCategories))
    Assert ($logEnabled.GetValue($null) -eq $true) 'Applying with logging checked must re-enable the logger'
    Assert ($type.GetField('loggingEnabled', $flags).GetValue($powerMain) -eq $true) 'Re-enabled logging preference must be retained'
    Invoke-Main 'FlashTrayIcon'
    Assert $flashTimer.Enabled 'Flash timer must start'
    Assert ($notifier.Icon -eq $invGray) 'Flash must use cached inverted icon'
    Invoke-Main 'FlashTimer_Tick' @($null, [EventArgs]::Empty)
    Invoke-Main 'FlashTrayIcon'
    Assert ((Get-Field 'flashStep') -eq 1) 'Overlapping flashes must be coalesced'
    for ($i = 0; $i -lt 3; $i++) { Invoke-Main 'FlashTimer_Tick' @($null, [EventArgs]::Empty) }
    Assert (-not $flashTimer.Enabled) 'Animation must stop after four steps'
    Assert ($notifier.Icon -eq $gray) 'Animation must restore schedule state'
    $keyboardMain = [Runtime.Serialization.FormatterServices]::GetUninitializedObject([KeepAwakeKeyboardStub])
    [GC]::SuppressFinalize($keyboardMain)
    foreach ($entry in @{
        KTrayNotifier = $notifier; flashTimer = $flashTimer; colorIcon = $original; grayIcon = $gray;
        invertedColorIcon = $invColor; invertedGrayIcon = $invGray;
        AppEnabled = [uint16]1; AppUseSchedule = [uint16]0
    }.GetEnumerator()) {
        $type.GetField($entry.Key, $flags).SetValue($keyboardMain, $entry.Value)
    }
    $fire = $type.GetMethod('Fire', $flags)
    $keyboardMain.Result = 2
    $fire.Invoke($keyboardMain, @([byte]0x87, [byte]0))
    Assert ($keyboardMain.Calls -eq 1 -and $keyboardMain.LastLength -eq 2) 'Successful heartbeat must submit one SendInput batch'
    Assert $flashTimer.Enabled 'Successful SendInput must trigger tray flash'
    $flashTimer.Stop()
    $keyboardMain.Result = 0
    $fire.Invoke($keyboardMain, @([byte]0x87, [byte]0))
    Assert ($keyboardMain.Calls -eq 2 -and -not $flashTimer.Enabled) 'Blocked SendInput must not flash or send an unmatched release'
    $keyboardMain.Result = 1
    $fire.Invoke($keyboardMain, @([byte]0x87, [byte]0))
    Assert ($keyboardMain.Calls -eq 4 -and $keyboardMain.LastLength -eq 1) 'Partial insertion must attempt a single recovery release'
    Assert ($keyboardMain.LastFlags -eq 2 -and $keyboardMain.LastKey -eq 0x87) 'Recovery must release F24, not press again'
    Assert (-not $flashTimer.Enabled) 'Partial insertion must not indicate a successful heartbeat'
    $type.GetField('AppEnabled', $flags).SetValue($keyboardMain, [uint16]0)
    $fire.Invoke($keyboardMain, @([byte]0x87, [byte]0))
    Assert ($keyboardMain.Calls -eq 4) 'Stopped application must not submit input'
    $type.GetField('AppEnabled', $flags).SetValue($keyboardMain, [uint16]1)
    $type.GetField('AppUseSchedule', $flags).SetValue($keyboardMain, [uint16]1)
    $fire.Invoke($keyboardMain, @([byte]0x87, [byte]0))
    Assert ($keyboardMain.Calls -eq 4) 'Outside schedule must not submit input'
    $type.GetField('AppUseSchedule', $flags).SetValue($keyboardMain, [uint16]0)
    $type.GetField('shuttingDown', $flags).SetValue($keyboardMain, $true)
    $fire.Invoke($keyboardMain, @([byte]0x87, [byte]0))
    Assert ($keyboardMain.Calls -eq 4) 'Shutdown must not submit input'
    $type.GetField('shuttingDown', $flags).SetValue($keyboardMain, $false)
    $type.GetField('inputMethod', $flags).SetValue($keyboardMain, $legacyMethod)
    $fire.Invoke($keyboardMain, @([byte]0x87, [byte]0))
    Assert ($keyboardMain.LegacyCalls -eq 2 -and $keyboardMain.Calls -eq 4) 'Legacy selection must send one pair without also invoking SendInput'
    Assert ($keyboardMain.FirstLegacyFlags -eq 0 -and $keyboardMain.LastLegacyFlags -eq 2) 'Legacy method must press then release without extended-key flag'
    Assert ($keyboardMain.LegacyKey -eq 0x87 -and $keyboardMain.LegacyScan -eq 0) 'Legacy method must target F24 with scan code zero'
    Assert $flashTimer.Enabled 'Legacy heartbeat must retain tray flash'
    $flashTimer.Stop()
    $type.GetField('inputMethod', $flags).SetValue($keyboardMain, $sendInputMethod)
    $keyboardMain.Result = 2
    $fire.Invoke($keyboardMain, @([byte]0x87, [byte]0))
    Assert ($keyboardMain.Calls -eq 5 -and $keyboardMain.LegacyCalls -eq 2) 'Switching back must use SendInput only'
    $flashTimer.Stop()
    $type.GetField('inputMethod', $flags).SetValue($keyboardMain, $legacyMethod)
    $type.GetField('AppEnabled', $flags).SetValue($keyboardMain, [uint16]0)
    $fire.Invoke($keyboardMain, @([byte]0x87, [byte]0))
    Assert ($keyboardMain.LegacyCalls -eq 2) 'Stopped application must not submit legacy input'
    $type.GetField('AppEnabled', $flags).SetValue($keyboardMain, [uint16]1)
    $type.GetField('AppUseSchedule', $flags).SetValue($keyboardMain, [uint16]1)
    $fire.Invoke($keyboardMain, @([byte]0x87, [byte]0))
    Assert ($keyboardMain.LegacyCalls -eq 2) 'Outside schedule must not submit legacy input'
    $type.GetField('AppUseSchedule', $flags).SetValue($keyboardMain, [uint16]0)
    $type.GetField('shuttingDown', $flags).SetValue($keyboardMain, $true)
    $fire.Invoke($keyboardMain, @([byte]0x87, [byte]0))
    Assert ($keyboardMain.LegacyCalls -eq 2) 'Shutdown must not submit legacy input'
    $type.GetField('shuttingDown', $flags).SetValue($keyboardMain, $false)
    $type.GetField('inputMethod', $flags).SetValue($keyboardMain, $noneMethod)
    $fire.Invoke($keyboardMain, @([byte]0x87, [byte]0))
    Assert ($keyboardMain.Calls -eq 5 -and $keyboardMain.LegacyCalls -eq 2) 'None must not invoke SendInput or keybd_event'
    Assert (-not $flashTimer.Enabled) 'None must not flash because no heartbeat action occurred'
    Set-Field 'shuttingDown' $true
    Invoke-Main 'FlashTrayIcon'
    Assert (-not $flashTimer.Enabled) 'Shutdown must prevent new animations'
    $process = [Diagnostics.Process]::GetCurrentProcess()
    $userBefore = [KeepAwakeResourceProbe]::GetGuiResources($process.Handle, 1)
    $gdiBefore = [KeepAwakeResourceProbe]::GetGuiResources($process.Handle, 0)
    for ($i = 0; $i -lt 200; $i++) {
        foreach ($method in @('AddPowerBolt', 'ConvertIconToGrayscale', 'InvertIconColors')) {
            $icon = Invoke-Main $method @($original)
            $icon.Dispose()
        }
    }
    $userAfter = [KeepAwakeResourceProbe]::GetGuiResources($process.Handle, 1)
    $gdiAfter = [KeepAwakeResourceProbe]::GetGuiResources($process.Handle, 0)
    Assert ($userAfter -le $userBefore + 4) "USER resources grew from $userBefore to $userAfter"
    Assert ($gdiAfter -le $gdiBefore + 4) "GDI resources grew from $gdiBefore to $gdiAfter"
    Write-Output "Icon stress check (600 conversions): USER $userBefore -> $userAfter; GDI $gdiBefore -> $gdiAfter"
    $process.Dispose()
} finally {
    $flashTimer.Dispose()
    $pauseTimer.Dispose()
    $scheduleTimer.Dispose()
    $fireTimer.Dispose()
    $notifier.Dispose()
    $original.Dispose()
    $gray.Dispose()
    $invColor.Dispose()
    $invGray.Dispose()
    $start.Dispose()
    $stop.Dispose()
}
$config = [Activator]::CreateInstance($assembly.GetType('KSaver.KeepAwakeConfigurationForm'))
$about = [Activator]::CreateInstance($assembly.GetType('KSaver.KeepAwakeAbout'))
try {
    $configType = $config.GetType()
    $inputSelectorField = $configType.GetField('InputMethod', $flags)
    Assert ($null -ne $inputSelectorField) 'Configuration must provide an input-method selector'
    $inputSelector = $inputSelectorField.GetValue($config)
    Assert ($inputSelector.SelectedIndex -eq 0) 'Input method must default to SendInput'
    Assert ($inputSelector.DropDownStyle -eq [Windows.Forms.ComboBoxStyle]::DropDownList) 'Input method must be restricted to supported choices'
    Assert ($inputSelector.Items.Count -eq 3 -and $inputSelector.Items[0] -eq 'SendInput' -and $inputSelector.Items[1] -eq 'keybd_event' -and $inputSelector.Items[2] -eq 'None') 'Input method must offer SendInput, keybd_event, and None'
    Assert ($inputSelector.Parent.ClientRectangle.Contains($inputSelector.Bounds)) 'Input-method selector must fit in the settings group'
    Assert ($configType.GetField('MinutesToFire', $flags).GetValue($config).Minimum -eq 1) 'Minute minimum must be positive'
    Assert ($configType.GetField('HoursToClose', $flags).GetValue($config).Minimum -eq 1) 'Hour minimum must be positive'
    foreach ($field in @('ScheduleOneFrom', 'ScheduleOneTo', 'ScheduleTwoFrom', 'ScheduleTwoTo', 'ScheduleThreeFrom', 'ScheduleThreeTo', 'ScheduleFourFrom', 'ScheduleFourTo')) {
        $schedule.$field = [datetime]'2000-01-01T08:00:00'
    }
    $powerCheckbox = $configType.GetField('UsePowerManagement', $flags).GetValue($config)
    Assert (-not $powerCheckbox.Checked) 'Power checkbox must default unchecked'
    Assert ($powerCheckbox.Parent.ClientRectangle.Contains($powerCheckbox.Bounds)) 'Power checkbox must fit within its settings group'
    $settingsGroup = $configType.GetField('groupBox1', $flags).GetValue($config)
    $scheduleGroup = $configType.GetField('groupBox2', $flags).GetValue($config)
    Assert ($settingsGroup.Bottom -lt $scheduleGroup.Top -and $scheduleGroup.Bottom -le $config.ClientSize.Height) 'Expanded settings must not overlap or clip schedule controls'
    $loggingCheckbox = $configType.GetField('EnableLogging', $flags).GetValue($config)
    Assert ($null -ne $loggingCheckbox) 'Settings group must offer a logging checkbox'
    Assert ($loggingCheckbox.Parent.ClientRectangle.Contains($loggingCheckbox.Bounds)) 'Logging checkbox must fit within its settings group'
    $loggingButton = $configType.GetField('ConfigureLogging', $flags).GetValue($config)
    Assert ($null -ne $loggingButton) 'Settings group must offer logging category configuration'
    Assert ($loggingButton.Parent.ClientRectangle.Contains($loggingButton.Bounds)) 'Logging category button must fit within its settings group'
    $config.SetValues($main, [uint16]3, [uint16]1, [uint16]2, [uint16]1, [uint16]1, $schedule, $true, $legacyMethod, $false, $uiAndPowerLogCategories)
    Assert ($inputSelector.SelectedIndex -eq 1) 'Saved legacy method must select keybd_event'
    Assert $powerCheckbox.Checked 'Saved true preference must initialize checkbox checked'
    Assert (-not $loggingCheckbox.Checked) 'Saved false logging preference must initialize checkbox unchecked'
    Assert ($configType.GetField('cfgLoggingCategories', $flags).GetValue($config) -eq $uiAndPowerLogCategories) 'Saved logging categories must initialize configuration state'
    $config.SetValues($main, [uint16]3, [uint16]1, [uint16]2, [uint16]1, [uint16]1, $schedule, $false, $noneMethod, $true, $allLogCategories)
    Assert ($inputSelector.SelectedIndex -eq 2) 'Saved None method must select None'
    $config.SetValues($main, [uint16]3, [uint16]1, [uint16]2, [uint16]1, [uint16]1, $schedule, $false, $sendInputMethod, $true, $allLogCategories)
    Assert ($inputSelector.SelectedIndex -eq 0) 'Saved modern method must select SendInput'
    Assert (-not $powerCheckbox.Checked) 'Saved false preference must initialize checkbox unchecked'
    Assert $loggingCheckbox.Checked 'Saved true logging preference must initialize checkbox checked'
    $loggingPopupType = $assembly.GetType('KSaver.KeepAwakeLoggingForm')
    $loggingPopup = [Activator]::CreateInstance($loggingPopupType, @($true, $uiAndPowerLogCategories))
    try {
        $popupType = $loggingPopup.GetType()
        $popupEnable = $popupType.GetField('EnableLogging', $flags).GetValue($loggingPopup)
        $categoryList = $popupType.GetField('CategoryList', $flags).GetValue($loggingPopup)
        Assert $popupEnable.Checked 'Logging popup must initialize the master logging checkbox'
        Assert ($categoryList.Items.Count -eq 6) 'Logging popup must expose all six logging categories'
        Assert (-not $categoryList.GetItemChecked(0) -and $categoryList.GetItemChecked(1) -and -not $categoryList.GetItemChecked(2) -and -not $categoryList.GetItemChecked(3) -and $categoryList.GetItemChecked(4) -and -not $categoryList.GetItemChecked(5)) 'Logging popup must check only the saved categories'
        $popupType.GetMethod('SetAllCategories', $flags).Invoke($loggingPopup, @($false))
        Assert ($categoryList.CheckedItems.Count -eq 0) 'Select none must clear every logging category'
        $popupType.GetMethod('SetAllCategories', $flags).Invoke($loggingPopup, @($true))
        Assert ($categoryList.CheckedItems.Count -eq 6) 'Select all must check every logging category'
        $popupType.GetMethod('OKLogging_Click', $flags).Invoke($loggingPopup, @($null, [EventArgs]::Empty))
        Assert ($loggingPopup.SelectedCategories -eq $allLogCategories) 'Logging popup must return the selected category mask'
        Assert $loggingPopup.LoggingEnabled 'Logging popup must return the master logging state'
    } finally {
        $loggingPopup.Dispose()
    }
    Set-Field 'AppEnabled' ([uint16]0)
    $enabledEvent = $type.GetField('EnabledStateChanged', $flags).GetValue($main)
    $enabledEvent.DynamicInvoke(@($main, [EventArgs]::Empty))
    Assert (-not $configType.GetField('AppIsEnabled', $flags).GetValue($config).Checked) 'Configuration must reflect automatic pause'
    $version = [Diagnostics.FileVersionInfo]::GetVersionInfo($assembly.Location)
    $label = $about.GetType().GetField('label3', $flags).GetValue($about)
    Assert ($label.Text -eq "KeepAwake Version $($version.ProductVersion)") 'About must use assembly version and product name'
} finally {
    $config.Dispose()
    $about.Dispose()
}
Assert ($config.IsDisposed -and $about.IsDisposed) 'Dialogs must support deterministic disposal'
Assert ($null -eq $type.GetField('EnabledStateChanged', $flags).GetValue($main)) 'Configuration disposal must detach its enabled-state subscription'
Write-Output "PASS: $script:checks regression checks. No real KeepAwake registry settings, keyboard events, or power requests were used."
