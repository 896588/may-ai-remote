param([Parameter(Mandatory=$true)][string]$Peer,[switch]$Revoke,[string]$Id='MayLink',[string]$LegacyId='MayAiRemote')
$ErrorActionPreference='Stop'
$root=$PSScriptRoot
$log=Join-Path $root 'mobile-status.txt'
try {
    $address=[Net.IPAddress]::Parse($Peer)
    $bytes=$address.GetAddressBytes()
    if($bytes.Length -ne 4 -or $bytes[0] -ne 100 -or $bytes[1] -lt 64 -or $bytes[1] -gt 127){throw 'The device address is outside the private network.'}
    $Peer=$address.ToString()
    if((Get-Content -LiteralPath (Join-Path $root 'role.txt') -Raw).Trim() -ne 'host'){throw 'Enable incoming connections on this computer first.'}
    $names=@("$Id peer $Peer TCP","$Id peer $Peer UDP")
    $legacyNames=@("$LegacyId peer $Peer TCP","$LegacyId peer $Peer UDP")
    $marker=Join-Path $root "peer-$Peer.allowed"
    if($Revoke){
        Get-NetFirewallRule -Name ($names+$legacyNames) -ErrorAction SilentlyContinue | Remove-NetFirewallRule
        if(Test-Path -LiteralPath $marker){Remove-Item -LiteralPath $marker}
        Set-Content -LiteralPath $log -Value 'Access removed.' -Encoding UTF8
        exit 0
    }
    $vpn=Join-Path $env:ProgramFiles 'Tailscale\tailscale.exe'
    $status=& $vpn status --json | ConvertFrom-Json
    if($status.BackendState -ne 'Running' -or !$status.Self.UserID -or !$status.Peer){throw 'The private network is not connected.'}
    $device=$status.Peer.PSObject.Properties.Value | Where-Object {
        $_.Online -and $_.OS -in 'windows','android','ios' -and $_.TailscaleIPs -contains $Peer
    } | Select-Object -First 1
    if(!$device){throw 'The selected device is not online in your private network.'}
    $myIP=$status.Self.TailscaleIPs | Where-Object {$_ -match '^100\.'} | Select-Object -First 1
    $adapter=(Get-NetIPAddress -AddressFamily IPv4 -IPAddress $myIP -ErrorAction Stop).InterfaceAlias
    $exe=Join-Path $env:ProgramFiles 'Sunshine\sunshine.exe'
    if(!(Test-Path -LiteralPath $exe) -or (Get-Service SunshineService).Status -ne 'Running'){throw 'The streaming engine is not ready.'}
    $prior=Get-NetFirewallRule -Name ($names+$legacyNames) -ErrorAction SilentlyContinue
    if($prior){$prior | Remove-NetFirewallRule}
    try {
        $scope=@{Direction='Inbound';Action='Allow';Profile='Any';Program=$exe;InterfaceAlias=$adapter;RemoteAddress=$Peer}
        New-NetFirewallRule @scope -Name $names[0] -DisplayName $names[0] -Protocol TCP -LocalPort 47984,47989,48010 | Out-Null
        New-NetFirewallRule @scope -Name $names[1] -DisplayName $names[1] -Protocol UDP -LocalPort 47998,47999,48000,48002,48010 | Out-Null
        Set-Content -LiteralPath $marker -Value $Peer -Encoding Ascii
    } catch {
        Get-NetFirewallRule -Name $names -ErrorAction SilentlyContinue | Remove-NetFirewallRule
        throw
    }
    Set-Content -LiteralPath $log -Value 'Access added for the selected device.' -Encoding UTF8
    exit 0
} catch {
    Set-Content -LiteralPath $log -Value $_.Exception.Message -Encoding UTF8
    exit 1
}
