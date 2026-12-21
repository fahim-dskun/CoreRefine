#Requires -Version 7.0
param([string]$RestoreSource, [string]$VpkDll, [string]$Output = "artifacts/release")
$ErrorActionPreference = "Stop"
Push-Location (Split-Path $PSScriptRoot -Parent)
try {
    $version = ([xml](Get-Content Directory.Build.props -Raw)).Project.PropertyGroup.Version
    $stage = Join-Path $PWD "artifacts/stage-$([guid]::NewGuid().ToString('N'))"
    $out = [IO.Path]::GetFullPath($Output, $PWD.Path)
    if (Test-Path $out) { throw "Use a fresh output directory: $out" }
    $options = if ($RestoreSource) { @("-p:RestoreSources=$RestoreSource", "-p:NuGetAudit=false") }
    dotnet publish src/CoreRefine.App/CoreRefine.App.csproj -c Release -r win-x64 --self-contained true -m:1 --disable-build-servers -p:PublishSingleFile=false -p:DebugType=None -o $stage @options
    if ($LASTEXITCODE) { throw "Publish failed" }
    Copy-Item LICENSE,THIRD_PARTY_NOTICES.md $stage
    $pack = @("pack","--packId","CoreRefineDesktop","--packTitle","CoreRefine","--packAuthors","DSKUN.DEV",
        "--packVersion",$version,"--packDir",$stage,"--mainExe","CoreRefine.App.exe","--runtime","win-x64",
        "--channel","win","--noPortable","--icon","src/CoreRefine.App/Assets/corerefine.ico","--outputDir",$out,"--yes")
    if ($VpkDll) { dotnet $VpkDll @pack } else { vpk @pack }
    if ($LASTEXITCODE) { throw "Velopack failed" }
    $zip = "$out/CoreRefine-$version-win-x64-portable.zip"
    [IO.Compression.ZipFile]::CreateFromDirectory($stage, $zip)
    $pkg = Get-Item "$out/CoreRefineDesktop-$version-full.nupkg"
    $entry = (Get-Content "$out/releases.win.json" -Raw | ConvertFrom-Json).Assets
    if (@($entry).Count -ne 1 -or $entry.Type -ne 'Full' -or $entry.PackageId -ne 'CoreRefineDesktop' -or
        $entry.FileName -ne $pkg.Name -or $entry.Version -ne $version -or $entry.Size -ne $pkg.Length -or
        $entry.SHA256 -ne (Get-FileHash $pkg.FullName).Hash) { throw "Package and feed disagree" }
    Rename-Item "$out/CoreRefineDesktop-win-Setup.exe" "CoreRefine-$version-win-x64-Setup.exe"
    $assets = (Get-Content "$out/assets.win.json" -Raw).Replace("CoreRefineDesktop-win-Setup.exe", "CoreRefine-$version-win-x64-Setup.exe")
    $assets | Set-Content "$out/assets.win.json" -Encoding utf8
    foreach ($asset in ($assets | ConvertFrom-Json)) {
        if (!(Test-Path "$out/$($asset.RelativeFileName)" -PathType Leaf)) { throw "Missing Velopack asset" }
    }
    foreach ($path in $zip,$pkg.FullName) {
        $archive = [IO.Compression.ZipFile]::OpenRead($path)
        try {
            foreach ($file in "CoreRefine.App.exe","CoreRefine.App.dll","Velopack.dll","coreclr.dll","e_sqlite3.dll","rules/core-rules.v1.json","LICENSE","THIRD_PARTY_NOTICES.md") {
                $entries = @($archive.Entries | Where-Object { ($_.FullName.Replace('\','/') -replace '^lib/[^/]+/', '') -eq $file })
                if ($entries.Count -ne 1) { throw "Missing or duplicate $file in $path" }
                $stream = $entries[0].Open()
                try {
                    if ((Get-FileHash -InputStream $stream).Hash -ne (Get-FileHash "$stage/$file").Hash) { throw "Mismatch for $file" }
                } finally { $stream.Dispose() }
            }
        } finally { $archive.Dispose() }
    }
    $hashes = Get-ChildItem $out -File | Sort-Object Name | ForEach-Object { "$( (Get-FileHash $_.FullName).Hash )  $($_.Name)" }
    [IO.File]::WriteAllText("$out/SHA256SUMS.txt", ($hashes -join "`n") + "`n")
} finally { Pop-Location }
