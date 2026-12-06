$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (!(Test-Path -LiteralPath $compiler)) { throw 'Windows .NET Framework 4.x C# compiler not found.' }
$buildScratch = Join-Path ([IO.Path]::GetTempPath()) ('MayAiRemote-Build-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $buildScratch | Out-Null
Push-Location -LiteralPath $PSScriptRoot
try {
    $refs = @('/reference:System.Windows.Forms.dll','/reference:System.Drawing.dll','/reference:System.IO.Compression.FileSystem.dll','/reference:System.Web.Extensions.dll','/reference:System.Security.dll')
    $sources = @('Program.cs','ClipboardLink.cs','ClipboardSync.cs','TypingBridge.cs','BridgeTests.cs','Runtime.cs','MobileWindow.cs','SupportWindow.cs','SessionBar.cs','ConnectionDialogs.cs')
    $resources=@('Install.ps1','DisplayMode.ps1','DisplayPrimary.ps1','VirtualMonitorDevice.cs.txt','MobileAccess.ps1','Uninstall.ps1') | ForEach-Object { "/resource:$_,MayAiRemote.$_" }
    $selfTest = Join-Path $buildScratch 'MayAiRemote.SelfTest.exe'
    $enrollmentTest = Join-Path $buildScratch 'EnrollmentSmoke.exe'
    & $compiler /nologo /langversion:5 /target:exe "/out:$selfTest" @refs @sources @resources
    if ($LASTEXITCODE -ne 0) { throw 'Self test build failed.' }
    & $selfTest --self-test
    if ($LASTEXITCODE -ne 0) { throw 'Self test failed.' }
    & $compiler /nologo /langversion:5 /target:exe /main:EnrollmentSmoke "/out:$enrollmentTest" @refs @sources EnrollmentSmoke.cs
    if ($LASTEXITCODE -ne 0) { throw 'Enrollment test build failed.' }
    & $enrollmentTest
    if ($LASTEXITCODE -ne 0) { throw 'Enrollment test failed.' }
    & $compiler /nologo /langversion:5 /target:winexe /win32icon:assets/app.ico /out:MayAiRemote.exe @refs @sources @resources
    if ($LASTEXITCODE -ne 0) { throw 'App build failed.' }
} finally {
    Pop-Location
    foreach ($file in @($selfTest, $enrollmentTest)) {
        if ($file -and (Test-Path -LiteralPath $file)) { Remove-Item -LiteralPath $file }
    }
    Remove-Item -LiteralPath $buildScratch
}
