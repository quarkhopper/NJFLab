# Makes "Setup\Out\Porkshop Setup.exe" from the app that's built (AppMaker.All) and the code of the simulator. Needs nothing else,
# because the compiler for the installer is a part of Windows. The .NET that the simulator needs comes from this PC and goes along.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot; $out = "$PSScriptRoot\Out"; $made = "$out\Porkshop"
$csc = "$env:windir\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (Test-Path $made) { Remove-Item $made -Recurse -Force }
New-Item -ItemType Directory -Force "$made\Simulator\dotnet" | Out-Null

Copy-Item "$root\Viewer\Build\*" $made -Recurse -Exclude '*DontShipItWithYourGame*'
$net = "$env:ProgramFiles\dotnet"
# Published, because only then it looks for its own .NET (see NJFLab.Runner.csproj)
& "$net\dotnet.exe" publish "$root\Runner" -c Release -o "$made\Simulator" -p:DebugType=none --self-contained false -v q --nologo; if ($LASTEXITCODE) { throw 'The simulator did not build' }
$version = Get-ChildItem "$net\shared\Microsoft.NETCore.App" -Directory | Where-Object Name -like '10.0.*' | Sort-Object { [version]$_.Name } | Select-Object -Last 1 -ExpandProperty Name
# The part that starts .NET works for older versions too, so the newest one is fine
$starter = Get-ChildItem "$net\host\fxr" -Directory | Where-Object Name -notlike '*-*' | Sort-Object { [version]$_.Name } | Select-Object -Last 1 -ExpandProperty Name
foreach ($part in "host\fxr\$starter", "shared\Microsoft.NETCore.App\$version") {
  New-Item -ItemType Directory -Force (Split-Path "$made\Simulator\dotnet\$part") | Out-Null
  Copy-Item "$net\$part" "$made\Simulator\dotnet\$part" -Recurse
}
Copy-Item "$net\LICENSE.txt", "$net\ThirdPartyNotices.txt" "$made\Simulator\dotnet"

$with = '/nologo', '/target:winexe', '/platform:x64', '/optimize', "/win32icon:$PSScriptRoot\Porkshop.ico", "/win32manifest:$PSScriptRoot\Setup.manifest",
  '/r:System.IO.Compression.dll', '/r:System.IO.Compression.FileSystem.dll', '/r:System.Windows.Forms.dll', '/r:System.Drawing.dll', '/r:System.Core.dll'
& $csc @with "/out:$made\Uninstall.exe" "$PSScriptRoot\Setup.cs"; if ($LASTEXITCODE) { throw 'The uninstaller did not compile' }

Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
if (Test-Path "$out\program.zip") { Remove-Item "$out\program.zip" }
[IO.Compression.ZipFile]::CreateFromDirectory($made, "$out\program.zip", 'Optimal', $false)
& $csc @with "/out:$out\Porkshop Setup.exe" "/resource:$out\program.zip,program.zip" "$PSScriptRoot\Setup.cs"; if ($LASTEXITCODE) { throw 'The installer did not compile' }
Remove-Item "$out\program.zip"
"Porkshop Setup.exe: {0:0} MB, with .NET $version. Installed it's {1:0} MB" -f ((Get-Item "$out\Porkshop Setup.exe").Length / 1MB), ((Get-ChildItem $made -Recurse -File | Measure-Object Length -Sum).Sum / 1MB)
