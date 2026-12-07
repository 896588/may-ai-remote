$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (!(Test-Path -LiteralPath $compiler)) { throw 'Windows .NET Framework 4.x C# compiler not found.' }
$buildScratch = Join-Path ([IO.Path]::GetTempPath()) ('MayLink-Build-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $buildScratch | Out-Null
Push-Location -LiteralPath $PSScriptRoot
try {
    # Product id comes from Brand.cs so the name lives in one place.
    $brand = Get-Content -Raw -Encoding UTF8 -LiteralPath 'Brand.cs'
    $id = [regex]::Match($brand, 'const string Id = "([A-Za-z0-9]+)"').Groups[1].Value
    if (!$id) { throw 'Brand.Id not found in Brand.cs.' }

    # Every L.T/L.F key used in code must exist in lang\vi.txt (vi/en parity is checked by the self-test).
    $defined = @{}
    foreach ($line in Get-Content -Encoding UTF8 -LiteralPath 'lang\vi.txt') { if ($line -match '^([^#\s]\S*) = ') { $defined[$matches[1]] = $true } }
    $used = Select-String -Path *.cs -Pattern 'L\.[TF]\("([^"]+)"(?!\s*\+)' -AllMatches -Encoding UTF8 | ForEach-Object { $_.Matches } | ForEach-Object { $_.Groups[1].Value } |
        Where-Object { !$_.EndsWith('.') -and $_ -ne 'no.such.key' } | Sort-Object -Unique
    $missing = @($used | Where-Object { !$defined.ContainsKey($_) })
    if ($missing.Count) { throw ('Language keys missing in lang\vi.txt: ' + ($missing -join ', ')) }

    $refs = @('/reference:System.Windows.Forms.dll','/reference:System.Drawing.dll','/reference:System.IO.Compression.dll','/reference:System.IO.Compression.FileSystem.dll','/reference:System.Web.Extensions.dll','/reference:System.Security.dll')
    $sources = @('Brand.cs','Program.cs','MainWindow.cs','Lang.cs','Theme.cs','Features.cs','ClipboardLink.cs','ClipboardSync.cs','TypingBridge.cs','Runtime.cs','Pairing.cs','MobileWindow.cs','SessionBar.cs','ConnectionDialogs.cs','SelfTest.cs','BridgeTests.cs','FeatureTests.cs')
    $resources = @('Install.ps1','DisplayMode.ps1','DisplayPrimary.ps1','VirtualMonitorDevice.cs.txt','MobileAccess.ps1','Uninstall.ps1') | ForEach-Object { "/resource:$_,$id.$_" }
    $resources += @('vi','en') | ForEach-Object { "/resource:lang\$_.txt,$id.lang.$_.txt" }
    $selfTest = Join-Path $buildScratch "$id.SelfTest.exe"
    $enrollmentTest = Join-Path $buildScratch 'EnrollmentSmoke.exe'
    & $compiler /nologo /langversion:5 /target:exe "/out:$selfTest" @refs @sources @resources
    if ($LASTEXITCODE -ne 0) { throw 'Self test build failed.' }
    & $selfTest --self-test
    if ($LASTEXITCODE -ne 0) { throw 'Self test failed.' }
    & $compiler /nologo /langversion:5 /target:exe /main:EnrollmentSmoke "/out:$enrollmentTest" @refs @sources @resources EnrollmentSmoke.cs
    if ($LASTEXITCODE -ne 0) { throw 'Enrollment test build failed.' }
    & $enrollmentTest
    if ($LASTEXITCODE -ne 0) { throw 'Enrollment test failed.' }
    foreach ($script in 'Install.ps1','Uninstall.ps1','MobileAccess.ps1','DisplayMode.ps1','DisplayPrimary.ps1') {
        $errors = $null
        [void][Management.Automation.Language.Parser]::ParseFile((Resolve-Path $script), [ref]$null, [ref]$errors)
        if ($errors) { throw "$script has syntax errors: $($errors[0].Message)" }
    }
    & $compiler /nologo /langversion:5 /target:winexe /win32icon:assets/app.ico "/out:$id.exe" @refs @sources @resources
    if ($LASTEXITCODE -ne 0) { throw 'App build failed.' }
    Copy-Item -LiteralPath "$id.exe" -Destination "$id-Setup.exe" -Force
    Write-Output "Built $id.exe and $id-Setup.exe"
} finally {
    Pop-Location
    Remove-Item -LiteralPath $buildScratch -Recurse -Force
}
