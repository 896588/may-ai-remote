param([int]$Launcher,[switch]$Check,[string]$Id='MayLink',[string]$Name='May Link',[string]$LegacyId='MayAiRemote',[string]$Done)

$ErrorActionPreference='Stop'
if($Id -notmatch '^[A-Za-z][A-Za-z0-9]{2,31}$' -or $LegacyId -notmatch '^[A-Za-z][A-Za-z0-9]{2,31}$'){throw 'Invalid product id.'}
$root=Join-Path $env:LOCALAPPDATA $Id
$app=Join-Path $root "App\$Id.exe"
$data=@('App','Video','Sessions','Peers','Enrollment','Logs','clipboard-profile.dpapi','video-profile.txt','settings.txt',"migrated-from-$LegacyId.txt")
Add-Type -AssemblyName System.Windows.Forms
try {
    if(!(Test-Path -LiteralPath $app -PathType Leaf)){throw 'The installed app was not found for this Windows account.'}
    $rootItem=Get-Item -LiteralPath $root -Force
    if($rootItem.FullName -ne $root -or ($rootItem.Attributes -band [IO.FileAttributes]::ReparsePoint)){
        throw 'The app data folder is redirected. Its files were kept.'
    }
    $targets=foreach($entry in $data){
        $path=Join-Path $root $entry
        if(!(Test-Path -LiteralPath $path)){continue}
        $item=Get-Item -LiteralPath $path -Force
        if($item.FullName -ne $path -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)){
            throw 'An app path is redirected. Its files were kept.'
        }
        if($item.PSIsContainer -and (Get-ChildItem -LiteralPath $path -Recurse -Force -Attributes ReparsePoint | Select-Object -First 1)){
            throw 'An app folder contains a link. Its files were kept.'
        }
        $item
    }
    if($Check){
        Write-Output ('PASS: validated '+@($targets).Count+' app-owned removal paths; Received is excluded.')
        exit 0
    }
    if($Launcher -lt 1){throw "Start uninstall from $Name or Windows Settings."}
    $caller=Get-Process -Id $Launcher -ErrorAction SilentlyContinue
    if($caller -and $caller.Path -eq $app -and !$caller.WaitForExit(20000)){throw "Close $Name and try again."}
    $running=Get-Process -Name $Id -ErrorAction SilentlyContinue | Where-Object Path -eq $app
    foreach($process in $running){
        if(!$process.CloseMainWindow() -or !$process.WaitForExit(10000)){throw "Close $Name and try again."}
    }
    $video=Join-Path $root 'Video'
    if(Get-Process -Name Moonlight -ErrorAction SilentlyContinue | Where-Object { $_.Path -and $_.Path.StartsWith($video+'\',[StringComparison]::OrdinalIgnoreCase) }){
        throw 'Close the active desktop stream and try again.'
    }
    # Rules this app created, plus device-access rules inherited from 0.4.x.
    $rules=Get-NetFirewallRule -ErrorAction SilentlyContinue | Where-Object {
        $_.Name -in "$Id clipboard over Tailscale","$Id pairing over Tailscale","$Id Sunshine temporary firewall block" -or
        $_.Name -match ('^('+$Id+'|'+$LegacyId+') peer 100\.\d{1,3}\.\d{1,3}\.\d{1,3} (TCP|UDP)$')
    }
    if($rules){$rules | Remove-NetFirewallRule}
    try { Get-ScheduledTask -TaskName $Id,"$Id Open" -ErrorAction SilentlyContinue | Unregister-ScheduledTask -Confirm:$false } catch { }
    $startup='HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
    if(Get-ItemProperty -LiteralPath $startup -Name $Id -ErrorAction SilentlyContinue){Remove-ItemProperty -LiteralPath $startup -Name $Id}
    $shortcut=Join-Path ([Environment]::GetFolderPath('Programs')) "$Name.lnk"
    if(Test-Path -LiteralPath $shortcut){Remove-Item -LiteralPath $shortcut}
    foreach($item in $targets){
        if($item.PSIsContainer){Remove-Item -LiteralPath $item.FullName -Recurse -Force}
        else {Remove-Item -LiteralPath $item.FullName -Force}
    }
    $entry="HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\$Id"
    if(Test-Path -LiteralPath $entry){Remove-Item -LiteralPath $entry}
    if(!$Done){$Done="$Name was removed. Files in Received and shared system components were kept."}
    [void][Windows.Forms.MessageBox]::Show($Done,$Name)
    exit 0
} catch {
    if($Check){Write-Error $_; exit 1}
    [void][Windows.Forms.MessageBox]::Show($_.Exception.Message,$Name,[Windows.Forms.MessageBoxButtons]::OK,[Windows.Forms.MessageBoxIcon]::Error)
    exit 1
} finally {
    if((Split-Path -Leaf $PSCommandPath) -match ('^'+$Id+'-Uninstall-[a-f0-9]{32}\.ps1$')){
        Remove-Item -LiteralPath $PSCommandPath -ErrorAction SilentlyContinue
    }
}
