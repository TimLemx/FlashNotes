# End-to-end test: show/hide via hotkey + automatic saving.
# Sends real key presses to the desktop session - don't run it while working by hand.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing

Add-Type -Namespace Smoke -Name Win -MemberDefinition @'
// lpClassName must be a real null pointer; a $null string would marshal as "" and never match.
[DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "FindWindowW")] public static extern IntPtr FindWindow(IntPtr lpClassName, string lpWindowName);
[DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hWnd);
[DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
[DllImport("user32.dll")] public static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);
'@

$VK_CONTROL = 0x11; $VK_SHIFT = 0x10; $VK_SPACE = 0x20; $KEYUP = 0x0002

function Send-HotKey {
    [Smoke.Win]::keybd_event($VK_CONTROL, 0, 0, [UIntPtr]::Zero)
    [Smoke.Win]::keybd_event($VK_SHIFT,   0, 0, [UIntPtr]::Zero)
    [Smoke.Win]::keybd_event($VK_SPACE,   0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 60
    [Smoke.Win]::keybd_event($VK_SPACE,   0, $KEYUP, [UIntPtr]::Zero)
    [Smoke.Win]::keybd_event($VK_SHIFT,   0, $KEYUP, [UIntPtr]::Zero)
    [Smoke.Win]::keybd_event($VK_CONTROL, 0, $KEYUP, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 900
}

function Get-FlashWindow { [Smoke.Win]::FindWindow([IntPtr]::Zero, 'FlashNotes') }

# Returns ONLY the result object - any other output in the function would otherwise
# end up in the pipeline's return value as well.
function Test-Step($name, $condition) {
    [pscustomobject]@{ Name = $name; Passed = [bool]$condition }
}

$notesDir = Join-Path $env:LOCALAPPDATA 'FlashNotes\notes'
$results = @()

# --- Start (first run: window should be visible) ---
$exe = Join-Path (Split-Path -Parent $PSScriptRoot) 'bin\Debug\net9.0\FlashNotes.exe'
Start-Process -FilePath $exe | Out-Null
Start-Sleep -Seconds 5

$hwnd = Get-FlashWindow
$results += Test-Step 'Fenster existiert nach dem Start' ($hwnd -ne [IntPtr]::Zero)
$results += Test-Step 'Fenster ist beim ersten Start sichtbar' ([Smoke.Win]::IsWindowVisible($hwnd))

# --- Screenshot for visual inspection ---
$bounds = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
$bmp = New-Object System.Drawing.Bitmap($bounds.Width, $bounds.Height)
$gfx = [System.Drawing.Graphics]::FromImage($bmp)
$gfx.CopyFromScreen($bounds.Location, [System.Drawing.Point]::Empty, $bounds.Size)
$shot = Join-Path $env:TEMP 'flashnotes-shot.png'
$bmp.Save($shot, [System.Drawing.Imaging.ImageFormat]::Png)
$gfx.Dispose(); $bmp.Dispose()
Write-Output "     Screenshot: $shot"

# --- Hotkey: hide ---
Send-HotKey
$results += Test-Step 'Hotkey blendet das fokussierte Fenster aus' (-not [Smoke.Win]::IsWindowVisible($hwnd))

# --- Hotkey: show and take focus ---
Send-HotKey
$visible = [Smoke.Win]::IsWindowVisible($hwnd)
$results += Test-Step 'Hotkey blendet das Fenster wieder ein' $visible
$focused = ([Smoke.Win]::GetForegroundWindow() -eq $hwnd)
$results += Test-Step 'Fenster hat nach dem Hotkey den Vordergrund' $focused

# --- Automatic saving ---
if ($focused) {
    $marker = "Autosave-Probe $(Get-Date -Format HH:mm:ss)"
    [System.Windows.Forms.SendKeys]::SendWait($marker)
    Start-Sleep -Milliseconds 1200   # debounce is 500 ms

    $hit = Get-ChildItem $notesDir -Filter *.json |
        Where-Object { (Get-Content $_.FullName -Raw) -match 'Autosave-Probe' }
    $results += Test-Step 'Getippter Text liegt ohne Speichern-Klick auf der Platte' ($null -ne $hit)

    # --- Losing focus keeps the window open (it only hides via Esc/hotkey) ---
    # Synthetic Alt+Tab is unreliable; a freshly started process, on the other hand, is
    # guaranteed the foreground by the system and thus forces the focus loss.
    # Deliberately cmd.exe and not notepad: on Windows 11 notepad is a Store app whose real
    # window belongs to a different PID - a leftover Notepad then holds on to the foreground
    # and makes every following test run fail.
    $thief = Start-Process cmd -ArgumentList '/c', 'timeout /t 8 >nul' -PassThru
    Start-Sleep -Milliseconds 1500

    # Only judge if the thief really got the foreground. Windows occasionally refuses the
    # focus change (foreground lock) - then the app did nothing wrong and a FAIL would
    # simply be a lie.
    if ([Smoke.Win]::GetForegroundWindow() -eq $hwnd) {
        Write-Output 'SKIP Fokusverlust (Fokus-Dieb kam nicht in den Vordergrund)'
    }
    else {
        $results += Test-Step 'Fokusverlust laesst das Fenster offen' ([Smoke.Win]::IsWindowVisible($hwnd))

        # Covered but open: the hotkey brings it to the front instead of hiding it.
        Send-HotKey
        $results += Test-Step 'Hotkey holt das verdeckte Fenster nach vorne' (
            [Smoke.Win]::IsWindowVisible($hwnd) -and [Smoke.Win]::GetForegroundWindow() -eq $hwnd)
    }

    Stop-Process -Id $thief.Id -Force -ErrorAction SilentlyContinue
    Start-Sleep -Milliseconds 800

    # --- Esc hides ---
    [System.Windows.Forms.SendKeys]::SendWait('{ESC}')
    Start-Sleep -Milliseconds 600
    $results += Test-Step 'Esc blendet ins Tray aus' (-not [Smoke.Win]::IsWindowVisible($hwnd))
}
else {
    Write-Output 'SKIP Autosave-, Fokusverlust- und Esc-Test (kein Vordergrundfokus)'
}

# --- A second launch wakes up the running instance instead of starting another one ---
Start-Process -FilePath $exe | Out-Null
Start-Sleep -Seconds 3
$count = @(Get-Process -Name FlashNotes -ErrorAction SilentlyContinue).Count
$results += Test-Step 'Zweitstart erzeugt keinen zweiten Prozess' ($count -eq 1)
$results += Test-Step 'Zweitstart blendet die laufende Instanz ein' ([Smoke.Win]::IsWindowVisible($hwnd))

Stop-Process -Name FlashNotes -Force -ErrorAction SilentlyContinue

Write-Output ''
foreach ($r in $results) {
    $mark = if ($r.Passed) { 'OK  ' } else { 'FAIL' }
    Write-Output "$mark $($r.Name)"
}
$passed = @($results | Where-Object { $_.Passed }).Count
Write-Output ''
Write-Output "Ergebnis: $passed/$($results.Count) Tests bestanden"
if ($passed -ne $results.Count) { exit 1 }
