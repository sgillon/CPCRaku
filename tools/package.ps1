<#
.SYNOPSIS
    Builds a release of CPCRaku for Windows and Linux, each in an archive
    ready to hand out.

.DESCRIPTION
    Runs the tests, then publishes CPCRaku for win-x64 and linux-x64 as a
    single program, twice, as MZRaku's releases are:

    - CPCRaku-<version>-<rid>: small (about 2 MB zipped). SDL is inside
      the program, but the .NET 10 runtime must be installed.
    - CPCRaku-<version>-<rid>-standalone: about 34 MB. The .NET runtime is
      inside it too, so nothing needs installing.

    Beside the program go the ROMs, the game profiles,
    the README, the licence, the example settings, the testers' guide, the
    list of games tested and the guide to making a game profile. Only
    files git tracks are copied, so nothing local slips in.

    Windows gets a zip. Linux gets a .tar.gz made in WSL, so the program
    keeps its execute permission; without WSL it gets a zip, and testers
    must chmod +x it.

    Output: artifacts\CPCRaku-<version>-<rid>[-standalone].zip / .tar.gz,
    where the version comes from Directory.Build.props.

.PARAMETER SkipTests
    Don't run the tests first.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File tools\package.ps1
#>
param([switch]$SkipTests)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

$version = ([xml](Get-Content (Join-Path $root 'Directory.Build.props'))).Project.PropertyGroup.Version
$artifacts = Join-Path $root 'artifacts'
New-Item -ItemType Directory -Force $artifacts | Out-Null

function Invoke-Checked([string]$what, [scriptblock]$command) {
    & $command
    if ($LASTEXITCODE -ne 0) { throw "$what failed (exit code $LASTEXITCODE)." }
}

if (-not $SkipTests) {
    Write-Host "Testing..."
    Invoke-Checked 'The tests' { dotnet test -c Release -nologo -v q }
}

# The files beside the program, as git has them.
$shipped = @(git ls-files roms profiles) + @('README.md', 'LICENSE', 'settings.example.ini')
if ($LASTEXITCODE -ne 0) { throw "git ls-files failed." }

$builds = foreach ($rid in @('win-x64', 'linux-x64')) {
    @{ Rid = $rid; Standalone = $false; Name = "CPCRaku-$version-$rid" }
    @{ Rid = $rid; Standalone = $true; Name = "CPCRaku-$version-$rid-standalone" }
}

foreach ($build in $builds) {
    $rid = $build.Rid
    $name = $build.Name
    $stage = Join-Path $artifacts $name
    Write-Host "Publishing $name..."
    # Emptied rather than deleted: an Explorer window open on it holds the folder.
    if (Test-Path $stage) { Get-ChildItem $stage -Force | Remove-Item -Recurse -Force }

    # The standalone build carries the .NET runtime, compressed; the small
    # one uses the runtime installed (compression needs a self-contained build).
    $runtime = if ($build.Standalone) {
        @('--self-contained', 'true', '-p:EnableCompressionInSingleFile=true')
    } else {
        @('--self-contained', 'false')
    }
    Invoke-Checked "Publishing $name" {
        dotnet publish src\CPCRaku -c Release -r $rid @runtime -nologo -v q -o $stage `
            -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=embedded
    }

    # The build copies whatever is in roms and profiles; ship what git tracks.
    foreach ($folder in @('roms', 'profiles')) {
        $path = Join-Path $stage $folder
        if (Test-Path $path) { Remove-Item -Recurse -Force $path }
    }
    foreach ($file in $shipped) {
        $to = Join-Path $stage $file
        New-Item -ItemType Directory -Force (Split-Path -Parent $to) | Out-Null
        Copy-Item -LiteralPath (Join-Path $root $file) -Destination $to
    }
    Copy-Item (Join-Path $root 'docs\testing.md') (Join-Path $stage 'TESTING.md')
    Copy-Item (Join-Path $root 'docs\making-a-profile.md') (Join-Path $stage 'PROFILES.md')
    Copy-Item (Join-Path $root 'docs\games-tested.md') (Join-Path $stage 'GAMES.md')

    $exe = if ($rid -like 'win-*') { 'CPCRaku.exe' } else { 'CPCRaku' }
    if (-not (Test-Path (Join-Path $stage $exe))) { throw "The publish made no $exe." }
    $extra = Get-ChildItem $stage -File | Where-Object { $_.Name -notin @($exe, 'README.md', 'LICENSE', 'settings.example.ini', 'TESTING.md', 'PROFILES.md', 'GAMES.md') }
    if ($extra) { Write-Warning "Unexpected files beside the program: $($extra.Name -join ', ')" }

    $zip = Join-Path $artifacts "$name.zip"
    $tar = Join-Path $artifacts "$name.tar.gz"
    foreach ($old in @($zip, $tar)) { if (Test-Path $old) { Remove-Item -Force $old } }

    $wsl = Get-Command wsl.exe -ErrorAction SilentlyContinue
    if ($rid -like 'linux-*' -and $wsl) {
        # Made in WSL, with the program executable and everything else plain.
        $unixArtifacts = (& wsl.exe wslpath -a ($artifacts -replace '\\', '/')).Trim()
        $script = (& wsl.exe wslpath -a ((Join-Path $PSScriptRoot 'package-linux.sh') -replace '\\', '/')).Trim()
        Invoke-Checked 'Making the Linux archive' { wsl.exe -e sh $script $unixArtifacts $name }
        Write-Host "Made $tar"
    }
    else {
        if ($rid -like 'linux-*') { Write-Warning 'No WSL: the Linux build goes in a zip, and testers must chmod +x CPCRaku.' }
        # Windows' own tar (bsdtar) writes a zip with / in its paths, as zips
        # should have; Compress-Archive in Windows PowerShell writes \.
        # By its full path: started from Git Bash, "tar.exe" would be Git's GNU
        # tar, which can't make zips.
        $bsdtar = Join-Path $env:SystemRoot 'System32\tar.exe'
        Invoke-Checked 'Making the zip' { & $bsdtar -a -c -f $zip -C $artifacts $name }
        Write-Host "Made $zip"
    }
}
