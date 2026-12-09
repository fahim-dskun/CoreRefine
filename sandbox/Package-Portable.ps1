[CmdletBinding()]
param(
    [Parameter(Mandatory)] [ValidatePattern('^sandbox-[0-9a-f]{32}$')] [string] $ValidatedRun,
    [string] $RestoreSource
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$artifacts = Join-Path $repo 'artifacts'
$run = Get-Item -LiteralPath (Join-Path $artifacts $ValidatedRun)
if ($run.Parent.FullName -ne $artifacts -or $run.Name -notmatch '^sandbox-[0-9a-f]{32}$' -or
    $run.Attributes.HasFlag([IO.FileAttributes]::ReparsePoint)) {
    throw 'Use the name of a CoreRefine Sandbox run in artifacts.'
}
$report = Get-Content -LiteralPath (Join-Path $run.FullName 'Results\validation.json') -Raw | ConvertFrom-Json
if ($report.passed -ne $true) { throw 'The staged build did not pass Sandbox validation.' }

$stagedApp = Join-Path $run.FullName 'Input\App'
$exeName = 'CoreRefine.App.exe'
$version = (Get-Item -LiteralPath (Join-Path $stagedApp $exeName)).VersionInfo.ProductVersion.Split('+')[0]
if ($version -notmatch '^\d+\.\d+\.\d+(?:-[A-Za-z0-9.-]+)?$') { throw 'Unexpected application version.' }

$portable = Join-Path $artifacts 'portable'
if (Test-Path -LiteralPath $portable) {
    $item = Get-Item -LiteralPath $portable -Force
    if (!$item.PSIsContainer -or $item.Attributes.HasFlag([IO.FileAttributes]::ReparsePoint)) {
        throw 'artifacts\portable must be a regular directory.'
    }
}
$buildName = "CoreRefine-$version-$ValidatedRun"
$build = Join-Path $portable $buildName
New-Item -ItemType Directory -Path $build | Out-Null
$checksums = @()
$packages = foreach ($mode in @('self-contained', 'framework-dependent')) {
    $folder = Join-Path $build $mode
    if ($mode -eq 'self-contained') {
        Copy-Item -LiteralPath $stagedApp -Destination $folder -Recurse
    } else {
        $restoreOptions = if ($RestoreSource) { @("-p:RestoreSources=$RestoreSource", '-p:NuGetAudit=false') }
        dotnet publish (Join-Path $repo 'src\CoreRefine.App\CoreRefine.App.csproj') -c Release -r win-x64 --self-contained false --disable-build-servers -m:1 --output $folder @restoreOptions | Out-Host
        if ($LASTEXITCODE -ne 0) { throw "Framework-dependent build failed (dotnet exit $LASTEXITCODE)." }
        Copy-Item -LiteralPath (Join-Path $stagedApp 'LICENSE'), (Join-Path $stagedApp 'THIRD_PARTY_NOTICES.md') -Destination $folder
    }

    $zipName = "CoreRefine-$version-win-x64-$mode.zip"
    $zip = Join-Path $build $zipName
    Compress-Archive -Path (Join-Path $folder '*') -DestinationPath $zip -CompressionLevel Optimal
    $archive = [IO.Compression.ZipFile]::OpenRead($zip)
    try {
        foreach ($name in @($exeName, 'CoreRefine.App.dll', 'rules/core-rules.v1.json', 'LICENSE', 'THIRD_PARTY_NOTICES.md')) {
            $entry = $archive.GetEntry($name)
            if (!$entry) { throw "Archive is missing $name." }
            $stream = $entry.Open()
            try {
                if ((Get-FileHash -InputStream $stream).Hash -ne (Get-FileHash -LiteralPath (Join-Path $folder $name)).Hash) {
                    throw "Archive content differs for $name."
                }
            } finally { $stream.Dispose() }
        }
    } finally { $archive.Dispose() }
    $hash = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant()
    $checksums += "$hash  $zipName"
    [ordered]@{ mode = $mode; executable = "latest/$mode/$exeName"; zip = "latest/$zipName"; sha256 = $hash }
}
$checksums | Set-Content -LiteralPath (Join-Path $build 'SHA256SUMS.txt') -Encoding ascii
$index = [ordered]@{
    version = $version
    architecture = 'win-x64'
    validationReport = "../$ValidatedRun/Results/validation.json"
    packages = @($packages)
}
$temporaryIndex = Join-Path $portable ("latest-" + [guid]::NewGuid().ToString('N') + '.tmp')
$index | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $temporaryIndex -Encoding UTF8
$index | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $build 'BUILD.json') -Encoding UTF8
$latest = Join-Path $portable 'latest'
$previous = $null
if (Test-Path -LiteralPath $latest) {
    $existing = Get-Item -LiteralPath $latest -Force
    if (!$existing.PSIsContainer -or $existing.Attributes.HasFlag([IO.FileAttributes]::ReparsePoint) -or
        $existing.Parent.FullName -ne $portable -or !(Test-Path -LiteralPath (Join-Path $latest 'BUILD.json'))) {
        throw 'The existing latest folder is not a CoreRefine portable build.'
    }
    $previous = Join-Path $portable ('previous-' + [guid]::NewGuid().ToString('N'))
    [IO.Directory]::Move($latest, $previous)
}
try {
    [IO.Directory]::Move($build, $latest)
} catch {
    if ($previous -and !(Test-Path -LiteralPath $latest)) { [IO.Directory]::Move($previous, $latest) }
    throw
}
Move-Item -LiteralPath $temporaryIndex -Destination (Join-Path $portable 'latest.json') -Force
$latest
