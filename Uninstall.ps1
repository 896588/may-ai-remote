param([int]$Launcher,[switch]$Check)

$ErrorActionPreference='Stop'
$root=Join-Path $env:LOCALAPPDATA 'MayAiRemote'
$app=Join-Path $root 'App\MayAiRemote.exe'
$data=@('App','Video','Sessions','Peers','Enrollment','clipboard-profile.dpapi','video-profile.txt')
Add-Type -AssemblyName System.Windows.Forms
try {
    if(!(Test-Path -LiteralPath $app -PathType Leaf)){throw 'The installed app was not found for this Windows account.'}
    $rootItem=Get-Item -LiteralPath $root -Force
    if($rootItem.FullName -ne $root -or ($rootItem.Attributes -band [IO.FileAttributes]::ReparsePoint)){
        throw 'The app data folder is redirected. Its files were kept.'
    }
    $targets=foreach($name in $data){
        $path=Join-Path $root $name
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
    if($Launcher -lt 1){throw 'Start uninstall from May AI Remote or Windows Settings.'}
    $caller=Get-Process -Id $Launcher -ErrorAction SilentlyContinue
    if($caller -and $caller.Path -eq $app -and !$caller.WaitForExit(20000)){throw 'Close May AI Remote and try again.'}
    $running=Get-Process -Name MayAiRemote -ErrorAction SilentlyContinue | Where-Object Path -eq $app
    foreach($process in $running){
        if(!$process.CloseMainWindow() -or !$process.WaitForExit(10000)){throw 'Close May AI Remote and try again.'}
    }
    $video=Join-Path $root 'Video'
    if(Get-Process -Name Moonlight -ErrorAction SilentlyContinue | Where-Object { $_.Path -and $_.Path.StartsWith($video+'\',[StringComparison]::OrdinalIgnoreCase) }){
        throw 'Close the active desktop stream and try again.'
    }
    $rules=Get-NetFirewallRule -Name 'MayAiRemote*' -ErrorAction SilentlyContinue | Where-Object {
        $_.Name -in 'MayAiRemote clipboard over Tailscale','MayAiRemote Sunshine TCP','MayAiRemote Sunshine UDP','MayAiRemote Sunshine temporary firewall block','MayAiRemote phone TCP','MayAiRemote phone UDP' -or
        $_.Name -match '^MayAiRemote peer 100\.\d{1,3}\.\d{1,3}\.\d{1,3} (TCP|UDP)$'
    }
    if($rules){$rules | Remove-NetFirewallRule}
    $startup='HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
    if(Get-ItemProperty -LiteralPath $startup -Name MayAiRemote -ErrorAction SilentlyContinue){Remove-ItemProperty -LiteralPath $startup -Name MayAiRemote}
    $shortcut=Join-Path ([Environment]::GetFolderPath('Programs')) 'May AI Remote.lnk'
    if(Test-Path -LiteralPath $shortcut){Remove-Item -LiteralPath $shortcut}
    foreach($item in $targets){
        if($item.PSIsContainer){Remove-Item -LiteralPath $item.FullName -Recurse -Force}
        else {Remove-Item -LiteralPath $item.FullName -Force}
    }
    $entry='HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\MayAiRemote'
    if(Test-Path -LiteralPath $entry){Remove-Item -LiteralPath $entry}
    [void][Windows.Forms.MessageBox]::Show('May AI Remote was removed. Files in Received and shared system components were kept.','May AI Remote')
    exit 0
} catch {
    if($Check){Write-Error $_; exit 1}
    [void][Windows.Forms.MessageBox]::Show($_.Exception.Message,'May AI Remote',[Windows.Forms.MessageBoxButtons]::OK,[Windows.Forms.MessageBoxIcon]::Error)
    exit 1
} finally {
    if((Split-Path -Leaf $PSCommandPath) -match '^MayAiRemote-Uninstall-[a-f0-9]{32}\.ps1$'){
        Remove-Item -LiteralPath $PSCommandPath -ErrorAction SilentlyContinue
    }
}
