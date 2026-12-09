$ErrorActionPreference = 'Stop'
if ($env:USERNAME -ne 'WDAGUtilityAccount' -or $PSScriptRoot -ne 'C:\CoreRefineInput' -or
    !(Test-Path -LiteralPath 'C:\CoreRefineResults' -PathType Container)) {
    throw 'The staged Windows Sandbox session is required.'
}
$result = [ordered]@{
    passed = $false
    windowsBuild = [Environment]::OSVersion.Version.ToString()
    userName = $env:USERNAME
    cleaning = $null
    ui = $null
    screenshots = @()
    error = $null
}

try {
    $catalog = Get-Content -LiteralPath "$PSScriptRoot\App\rules\core-rules.v1.json" -Raw | ConvertFrom-Json
    if (!$catalog.rules.Count) { throw 'Catalog is empty.' }
    $unvalidatedEnabled = @($catalog.rules | Where-Object { $_.executionEnabled -eq $true -and $_.validationStatus -ne 'ProductionReady' })
    if ($unvalidatedEnabled.Count -gt 0) {
        throw 'Non-ProductionReady rules must have executionEnabled=false.'
    }

    $local = Join-Path ([IO.Path]::GetTempPath()) 'CoreRefineSandbox'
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
    $check = Start-Process @processOptions
    $null = $check.Handle
    if (!$check.WaitForExit(90000)) {
        $check.Kill()
        throw 'Validation executable timed out.'
    }
    if ($check.ExitCode -ne 0) {
        $detail = Get-Content -LiteralPath $processOptions.RedirectStandardError -Raw
        throw "Validation executable exited with code $($check.ExitCode). $detail"
    }
    $result.cleaning = [IO.File]::ReadAllText($processOptions.RedirectStandardOutput).Trim()

    # Visual + functional GUI render pass inside Sandbox
    $shotsDir = 'C:\CoreRefineResults\shots'
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $appProc = Start-Process -FilePath "$local\App\CoreRefine.App.exe" -ArgumentList "--verify-render `"$shotsDir`"" -PassThru
    $appProc.WaitForExit(45000) | Out-Null
    $sw.Stop()
    if (-not $appProc.HasExited) {
        $appProc.Kill()
        throw 'CoreRefine.App.exe --verify-render timed out.'
    }
    if ($appProc.ExitCode -ne 0) {
        throw "CoreRefine.App.exe exited with code $($appProc.ExitCode)."
    }

    if (Test-Path $shotsDir) {
        $result.screenshots = @(Get-ChildItem $shotsDir -Filter '*.png' | Select-Object -ExpandProperty Name)
    }

    $result.ui = [ordered]@{
        renderPassMilliseconds = $sw.ElapsedMilliseconds
        screenshotCount = $result.screenshots.Count
    }
    $result.passed = $true
} catch {
    $result.error = $_.Exception.Message
} finally {
    if ($result.error -and $result.error.Length -gt 2048) {
        $result.error = $result.error.Substring(0, 2048)
    }
    $tmp = 'C:\CoreRefineResults\validation.tmp'
    $result | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath $tmp -Encoding UTF8
    Move-Item -LiteralPath $tmp -Destination 'C:\CoreRefineResults\validation.json' -Force
}
if (!$result.passed) { exit 1 }
