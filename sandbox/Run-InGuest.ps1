param([switch] $ServicingSmoke)

$ErrorActionPreference = 'Stop'
if ($env:USERNAME -ne 'WDAGUtilityAccount' -or $PSScriptRoot -ne 'C:\CoreRefineInput' -or
    !(Test-Path -LiteralPath 'C:\CoreRefineResults' -PathType Container)) {
    throw 'The staged Windows Sandbox session is required.'
}

if ($ServicingSmoke) {
    $validator = Join-Path $env:TEMP 'CoreRefineSandbox\Validation\Validation.exe'
    & $validator --servicing-smoke
    exit $LASTEXITCODE
}

$result = [ordered]@{
    passed = $false
    windowsBuild = [Environment]::OSVersion.Version.ToString()
    cleaning = $null
    ui = $null
    uiViewsChecked = @()
    screenshots = @()
    error = $null
}

function Write-ProgressLog($msg) {
    $line = "$(Get-Date -Format 'HH:mm:ss.fff') $msg"
    Add-Content -LiteralPath 'C:\CoreRefineResults\guest-progress.log' -Value $line -Encoding UTF8
}

try {
    Write-ProgressLog 'Guest script started.'
    $catalog = Get-Content -LiteralPath "$PSScriptRoot\App\rules\core-rules.v1.json" -Raw | ConvertFrom-Json
    if (!$catalog.rules.Count) {
        throw 'Staged catalog contains no rules.'
    }

    $local = Join-Path $env:TEMP 'CoreRefineSandbox'
    New-Item -ItemType Directory -Path $local | Out-Null
    foreach ($name in @('Validation', 'App')) {
        Copy-Item -LiteralPath "$PSScriptRoot\$name" -Destination $local -Recurse
    }

    $processOptions = @{
        FilePath = "$local\Validation\Validation.exe"
        WindowStyle = 'Hidden'
        RedirectStandardOutput = "$env:TEMP\corerefine-validation.txt"
        RedirectStandardError = "$env:TEMP\corerefine-validation-error.txt"
        PassThru = $true
    }
    Write-ProgressLog 'Running Validation.exe...'
    $check = Start-Process @processOptions
    $null = $check.Handle
    if (!$check.WaitForExit(120000)) {
        $check.Kill()
        throw 'Validation executable timed out.'
    }
    if ($check.ExitCode -ne 0) {
        $detail = Get-Content -LiteralPath $processOptions.RedirectStandardError -Raw
        throw "Validation executable exited with code $($check.ExitCode). $detail"
    }
    $result.cleaning = [IO.File]::ReadAllText($processOptions.RedirectStandardOutput).Trim()
    Write-ProgressLog "Validation.exe passed: $($result.cleaning)"

    $startup = [Diagnostics.Stopwatch]::StartNew()
    $app = Start-Process -FilePath "$local\App\CoreRefine.App.exe" -PassThru
    do {
        Start-Sleep -Milliseconds 100
        $app.Refresh()
        if ($app.HasExited) { throw "CoreRefine exited before opening a window ($($app.ExitCode))." }
    } until ($app.MainWindowHandle -ne [IntPtr]::Zero -or $startup.Elapsed.TotalSeconds -ge 30)
    if ($app.MainWindowHandle -eq [IntPtr]::Zero) { throw 'CoreRefine window startup timed out.' }
    $startup.Stop()
    Write-ProgressLog "CoreRefine.App.exe opened window in $($startup.ElapsedMilliseconds)ms."
    Start-Sleep -Seconds 3
    $app.Refresh()
    $workingSet = $app.WorkingSet64
    $privateBytes = $app.PrivateMemorySize64
    $cpuBefore = $app.TotalProcessorTime.TotalMilliseconds
    $idleTimer = [Diagnostics.Stopwatch]::StartNew()
    Start-Sleep -Seconds 2
    $app.Refresh()
    $idleTimer.Stop()
    $idleCpu = $app.TotalProcessorTime.TotalMilliseconds - $cpuBefore

    Add-Type -AssemblyName System.Drawing
    Add-Type -AssemblyName UIAutomationClient
    Add-Type -AssemblyName UIAutomationTypes
    Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class GuestCapture {
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr hWnd);
}
"@

    $hwnd = $app.MainWindowHandle
    [GuestCapture]::ShowWindow($hwnd, 9) | Out-Null
    [GuestCapture]::SetForegroundWindow($hwnd) | Out-Null
    Start-Sleep -Milliseconds 500

    function Save-GuestShot($name) {
        $rect = New-Object GuestCapture+RECT
        [GuestCapture]::GetWindowRect($hwnd, [ref]$rect) | Out-Null
        $w = [Math]::Max(100, $rect.Right - $rect.Left)
        $h = [Math]::Max(100, $rect.Bottom - $rect.Top)
        $bmp = New-Object System.Drawing.Bitmap $w, $h
        $g = [System.Drawing.Graphics]::FromImage($bmp)
        $g.CopyFromScreen($rect.Left, $rect.Top, 0, 0, (New-Object System.Drawing.Size($w, $h)))
        $g.Dispose()
        $path = "C:\CoreRefineResults\$name"
        $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
        $bmp.Dispose()
        $result.screenshots += $name
    }

    $rootEl = [System.Windows.Automation.AutomationElement]::FromHandle($hwnd)
    $buttons = $rootEl.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button)))

    Save-GuestShot "guest_home.png"
    Write-ProgressLog 'Captured guest_home.png'

    foreach ($tab in @("Smart Scan", "Applications", "Storage Analysis", "Clean", "Declutter Windows", "Startup apps", "Review & Apply", "System Repair", "Recovery", "Settings")) {
        foreach ($b in $buttons) {
            if ($b.Current.Name -eq $tab) {
                $b.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
                Start-Sleep -Milliseconds 450
                $result.uiViewsChecked += $tab
                $slug = $tab.ToLower().Replace(" & ", "_").Replace(" ", "_")
                Save-GuestShot "guest_${slug}.png"
                Write-ProgressLog "Captured guest_${slug}.png"
                break
            }
        }
    }

    $app.Refresh()
    $result.ui = [ordered]@{
        windowTitle = $app.MainWindowTitle
        windowStartupMilliseconds = $startup.ElapsedMilliseconds
        workingSetBytesAfterThreeSeconds = $workingSet
        privateBytesAfterThreeSeconds = $privateBytes
        processCpuMillisecondsBeforeNavigation = [long]$cpuBefore
        sampledIdleCpuMilliseconds = [math]::Round($idleCpu, 2)
        idleSampleMilliseconds = $idleTimer.ElapsedMilliseconds
        windowDpi = [GuestCapture]::GetDpiForWindow($hwnd)
    }
    if (!$app.CloseMainWindow() -or !$app.WaitForExit(10000)) {
        throw 'CoreRefine did not close after the window smoke check.'
    }
    $renderTimer = [Diagnostics.Stopwatch]::StartNew()
    $renderer = Start-Process -FilePath "$local\App\CoreRefine.App.exe" -PassThru -ArgumentList '--verify-render C:\CoreRefineResults\render'
    $null = $renderer.Handle
    if (!$renderer.WaitForExit(60000)) {
        $renderer.Kill()
        throw 'Desktop render verification timed out.'
    }
    if ($renderer.ExitCode -ne 0) {
        throw "Desktop render verification exited with code $($renderer.ExitCode). See render\render-error.txt."
    }
    $rendered = @(Get-ChildItem -LiteralPath 'C:\CoreRefineResults\render' -Filter '*.png' -File)
    if ($rendered.Count -ne 25) { throw "Expected 25 rendered views; found $($rendered.Count)." }
    foreach ($palette in @('blue', 'purple', 'teal')) {
        foreach ($mode in @('light', 'dark')) {
            if ("view_review_${palette}_${mode}.png" -notin $rendered.Name) {
                throw "Review render missing for $palette $mode."
            }
        }
    }
    $result.screenshots += @($rendered | ForEach-Object { "render/$($_.Name)" })
    $result.ui.renderPassMilliseconds = $renderTimer.ElapsedMilliseconds
    $result.passed = $true
} catch {
    $result.error = $_.Exception.Message
} finally {
    if ($result.error -and $result.error.Length -gt 2048) {
        $result.error = $result.error.Substring(0, 2048)
    }
    $temporaryResult = 'C:\CoreRefineResults\validation.tmp'
    $result | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath $temporaryResult -Encoding UTF8
    Move-Item -LiteralPath $temporaryResult -Destination 'C:\CoreRefineResults\validation.json'
}

if (!$result.passed) { exit 1 }
