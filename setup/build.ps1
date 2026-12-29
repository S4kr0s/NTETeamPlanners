# Builds the app and its setup: build\setup\NTEPlanner-<version>-Setup.exe and the .sha256 the updater reads. Needs the .NET 10 SDK.
$ErrorActionPreference = 'Stop'; Set-Location "$PSScriptRoot\.."; $version = (Get-Content VERSION).Trim(); $out = "$PWD\build"
function Ran($what) { if ($LASTEXITCODE) { throw "$what failed ($LASTEXITCODE)" } }
# The start content: game data and texts for a first start without internet. A few tries, the source is a public server.
for ($i = 1; -not (Test-Path "$out\seed.zip"); $i++) {
    New-Item $out -ItemType Directory -Force | Out-Null
    dotnet run --project cli -c Release -- seed build/seed.zip
    if ($LASTEXITCODE) { Remove-Item "$out\seed.zip" -ErrorAction Ignore; if ($i -ge 4) { throw 'no start content' }; Start-Sleep 30 }
}
if (Test-Path "$out\publish") { Remove-Item "$out\publish" -Recurse }
dotnet publish app -c Release -o "$out\publish" --nologo -v m; Ran 'dotnet publish'
Remove-Item "$out\publish\*.pdb"; Copy-Item LICENSE, THIRD_PARTY_NOTICES.md "$out\publish"
# Inno Setup, one known version, into the build folder only
$inno = "$out\tools\inno-7.1.1"
if (-not (Test-Path "$inno\ISCC.exe")) {
    New-Item "$out\tools" -ItemType Directory -Force | Out-Null; $exe = "$out\tools\innosetup.exe"; $ProgressPreference = 'SilentlyContinue'
    Invoke-WebRequest https://github.com/jrsoftware/issrc/releases/download/is-7_1_1/innosetup-7.1.1-x64.exe -OutFile $exe -UseBasicParsing
    if ((Get-FileHash $exe).Hash -ne '8a5a6711c3766a6e5fb74f280ba0e3551e719ce94538d901fdbd1f8f9920b3f0') { throw 'Inno Setup is not the file we know' }
    $p = Start-Process $exe "/PORTABLE=1 /CURRENTUSER /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /DIR=`"$inno`"" -Wait -PassThru; if ($p.ExitCode) { throw "Inno Setup: $($p.ExitCode)" }
}
& "$inno\ISCC.exe" /Qp "/DVersion=$version" "/DFiles=$out\publish" "/DOut=$out\setup" setup\setup.iss; Ran 'Inno Setup'
$setup = "$out\setup\NTEPlanner-$version-Setup.exe"; Set-Content "$setup.sha256" ((Get-FileHash $setup -Algorithm SHA256).Hash.ToLower() + "  NTEPlanner-$version-Setup.exe") -NoNewline
"Ready: $setup ({0:N1} MB)" -f ((Get-Item $setup).Length / 1MB)
