# Run from PowerShell 7 with the CS II modding toolchain configured.
$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot 'AutoKeybinder\AutoKeybinder.csproj'
$stage = Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid().ToString())
$expected = Join-Path $stage 'AutoKeybinder'
$parameters = @('-nologo', '-p:Configuration=Release', "-p:LocalModsPath=$stage")
$info = dotnet msbuild $project @parameters -t:BuildGetFullPaths -getProperty:DeployDir,LocalModsPath
if ($LASTEXITCODE) { throw 'Could not verify the staging path.' }
$paths = ($info | ConvertFrom-Json).Properties
if ($paths.LocalModsPath -ne $stage -or $paths.DeployDir -ne $expected -or (Test-Path -LiteralPath $stage)) {
    throw 'Unexpected deployment directory.'
}

dotnet run --project (Join-Path $PSScriptRoot 'tests\PlannerTests.csproj') -c Release
if ($LASTEXITCODE) { throw 'Planner tests failed.' }
dotnet msbuild $project @parameters -restore -t:Build -verbosity:quiet
if ($LASTEXITCODE) { throw 'CS II build failed.' }
pwsh -NoProfile -File (Join-Path $PSScriptRoot 'tests\NativeOptions.ps1')
if ($LASTEXITCODE) { throw 'Game settings smoke test failed.' }

$dist = Join-Path $PSScriptRoot 'dist'
$package = Join-Path $stage 'package\AutoKeybinder'
New-Item -ItemType Directory -Path $dist,$package -Force | Out-Null
$names = @('AutoKeybinder.dll','AutoKeybinder_win_x86_64.dll')
foreach ($name in $names) {
    Copy-Item -LiteralPath (Join-Path $expected $name) -Destination $package
}
$zip = Join-Path $dist 'Auto-Bulk-Keybinder-Windows.zip'
Compress-Archive -LiteralPath $package -DestinationPath $zip -Force
$archive = [IO.Compression.ZipFile]::OpenRead($zip)
try {
    $items = @($archive.Entries | Where-Object { $_.Name })
    if ($items.Count -ne 2) { throw 'Unexpected package contents.' }
    foreach ($item in $items) {
        if ($item.Name -notin $names -or $item.FullName.Replace('\','/') -ne "AutoKeybinder/$($item.Name)") {
            throw "Unexpected package file $($item.FullName)"
        }
        $stream = $item.Open()
        try {
            $hash = Get-FileHash -InputStream $stream
            if ($hash.Hash -ne (Get-FileHash -LiteralPath (Join-Path $expected $item.Name)).Hash) {
                throw "Archive verification failed for $($item.Name)"
            }
        } finally { $stream.Dispose() }
    }
} finally { $archive.Dispose() }
Write-Output "Verified $zip"
