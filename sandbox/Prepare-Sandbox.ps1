[CmdletBinding()]
param([string] $RestoreSource)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$artifacts = Join-Path $repo 'artifacts'
if (Test-Path -LiteralPath $artifacts) {
    $directory = Get-Item -LiteralPath $artifacts -Force
    if (!$directory.PSIsContainer -or ($directory.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw 'artifacts must be a regular directory in the repository.'
    }
}

$run = Join-Path $artifacts ('sandbox-' + [guid]::NewGuid().ToString('N'))
$inputFolder = Join-Path $run 'Input'
$outputFolder = Join-Path $run 'Results'
New-Item -ItemType Directory -Path $inputFolder, $outputFolder | Out-Null

$projects = @{
    Validation = 'sandbox\Validation\Validation.csproj'
    App = 'src\CoreRefine.App\CoreRefine.App.csproj'
}
foreach ($name in @('Validation', 'App')) {
    $restoreOptions = if ($RestoreSource) { @("-p:RestoreSources=$RestoreSource", '-p:NuGetAudit=false') }
    dotnet publish (Join-Path $repo $projects[$name]) -c Release -r win-x64 --self-contained --disable-build-servers -m:1 --output (Join-Path $inputFolder $name) @restoreOptions | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "Staging failed for $name (dotnet exit $LASTEXITCODE)." }
}
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Run-InGuest.ps1'), (Join-Path $PSScriptRoot 'Run-SystemValidation.ps1') -Destination $inputFolder
Copy-Item -LiteralPath (Join-Path $repo 'LICENSE'), (Join-Path $repo 'THIRD_PARTY_NOTICES.md') -Destination (Join-Path $inputFolder 'App')
$inputXml = [Security.SecurityElement]::Escape($inputFolder)
$outputXml = [Security.SecurityElement]::Escape($outputFolder)
$config = Join-Path $run 'CoreRefine-Test.wsb'
@"
<Configuration>
  <VGpu>Disable</VGpu>
  <Networking>Disable</Networking>
  <AudioInput>Disable</AudioInput>
  <VideoInput>Disable</VideoInput>
  <ProtectedClient>Enable</ProtectedClient>
  <PrinterRedirection>Disable</PrinterRedirection>
  <ClipboardRedirection>Disable</ClipboardRedirection>
  <MappedFolders>
    <MappedFolder>
      <HostFolder>$inputXml</HostFolder>
      <SandboxFolder>C:\CoreRefineInput</SandboxFolder>
      <ReadOnly>true</ReadOnly>
    </MappedFolder>
    <MappedFolder>
      <HostFolder>$outputXml</HostFolder>
      <SandboxFolder>C:\CoreRefineResults</SandboxFolder>
      <ReadOnly>false</ReadOnly>
    </MappedFolder>
  </MappedFolders>
  <LogonCommand>
    <Command>powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File C:\CoreRefineInput\Run-InGuest.ps1</Command>
  </LogonCommand>
</Configuration>
"@ | Set-Content -LiteralPath $config -Encoding UTF8
$config
