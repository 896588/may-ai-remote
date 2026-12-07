param(
    [Parameter(Mandatory=$true)][ValidateSet('host','client')][string]$Role,
    [Parameter(Mandatory=$true)][string]$AppDir,
    [string]$CacheDir,
    [string]$Id='MayLink',
    [string]$Name='May Link',
    [string]$Version='0.6.1',
    [string]$LegacyId='MayAiRemote',
    [string]$LegacyName='May AI Remote',
    [switch]$AppOnly,
    [switch]$UseCurrentDisplay
)
$ErrorActionPreference='Stop'
$progressLog=Join-Path $AppDir 'install-status.txt'
function Write-ProgressLine([string]$Message) {
    Add-Content -LiteralPath $progressLog -Value $Message -Encoding UTF8
    Write-Output $Message
}
function Get-Package($Name,$Uri,$Hash) {
    $dest=Join-Path $AppDir $Name
    if(!(Test-Path -LiteralPath $dest) -and $CacheDir) {
        $cached=Join-Path $CacheDir $Name
        if(Test-Path -LiteralPath $cached){Copy-Item -LiteralPath $cached -Destination $dest}
    }
    if(!(Test-Path -LiteralPath $dest)) {
        $partial="$dest.download"
        & curl.exe -fLsS --retry 1 --connect-timeout 10 --max-time 240 $Uri --output $partial
        if($LASTEXITCODE -ne 0){throw "Download $Name failed."}
        if((Get-FileHash -LiteralPath $partial).Hash -ne $Hash){throw "Unexpected SHA-256 for $Name."}
        Move-Item -LiteralPath $partial -Destination $dest
    }
    if((Get-FileHash -LiteralPath $dest).Hash -ne $Hash){throw "Unexpected SHA-256 for $Name."}
    return $dest
}
function Install-Package($File,$Extra='') {
    if((Get-AuthenticodeSignature -LiteralPath $File).Status -ne 'Valid'){throw "Invalid signature: $File"}
    $msiLog=Join-Path $AppDir ((Split-Path -Leaf $File)+'.log')
    $job=Start-Process msiexec.exe -ArgumentList "/i ""$File"" /qn /norestart /L*v ""$msiLog"" $Extra" -WindowStyle Hidden -Wait -PassThru
    if($job.ExitCode -notin 0,3010){throw "Windows Installer returned $($job.ExitCode) for $File."}
}
function Find-VirtualOutput {
    $probe=Join-Path $env:ProgramFiles 'Sunshine\tools\dxgi-info.exe'
    $log=Join-Path $env:ProgramFiles 'Sunshine\config\sunshine.log'
    if(!(Test-Path -LiteralPath $probe) -or !(Test-Path -LiteralPath $log)){return $null}
    $raw=Get-Content -LiteralPath $log -Raw
    $matches=[regex]::Matches([string]$raw,'(?s)Currently available display devices:\s*(\[\s*\{.*?\r?\n\])')
    if(!$matches.Count){return $null}
    return ($matches[$matches.Count-1].Groups[1].Value | ConvertFrom-Json) | Where-Object {$_.edid.manufacturer_id -eq 'MTT' -or $_.friendly_name -eq 'VDD by MTT'} | Select-Object -First 1
}
function Prepare-Display {
    $driver=Get-PnpDevice -PresentOnly -Class Display | Where-Object FriendlyName -eq 'Virtual Display Driver'
    if(!$driver) {
        Write-ProgressLine 'Installing the signed virtual display driver.'
        $archive=Get-Package 'VirtualDisplayDriver-x64.Driver.Only.zip' 'https://github.com/VirtualDrivers/Virtual-Display-Driver/releases/download/26.12.3/VirtualDisplayDriver-x64.Driver.Only.zip' '9238068c6288e05445381e7bfb111d71e1a554d44f5f9293d5156d181c83c066'
        $driverRoot=Join-Path $AppDir 'vdd'
        Expand-Archive -LiteralPath $archive -DestinationPath $driverRoot -Force
        if((Get-AuthenticodeSignature -LiteralPath (Join-Path $driverRoot 'MttVDD.cat')).Status -ne 'Valid'){throw 'Invalid virtual display driver catalog.'}
        $settingsRoot="$env:SystemDrive\VirtualDisplayDriver"
        New-Item -ItemType Directory -Force -Path $settingsRoot | Out-Null
        $target=Join-Path $settingsRoot 'vdd_settings.xml'
        if(!(Test-Path -LiteralPath $target)){
            [xml]$vdd=Get-Content -Raw -LiteralPath (Join-Path $driverRoot 'vdd_settings.xml')
            $vdd.vdd_settings.monitors.count='1'
            $list=$vdd.SelectSingleNode('/vdd_settings/resolutions')
            foreach($dimensions in @(@{w=1920;h=1080},@{w=1920;h=1200},@{w=2560;h=1440},@{w=2560;h=1600},@{w=3840;h=2160})){
                foreach($hz in 60,90,120,144,165,175){
                    if($list.SelectSingleNode("resolution[width='$($dimensions.w)' and height='$($dimensions.h)' and refresh_rate='$hz']")){continue}
                    $mode=$vdd.CreateElement('resolution')
                    $values=[ordered]@{width=$dimensions.w;height=$dimensions.h;refresh_rate=$hz}
                    foreach($entry in $values.GetEnumerator()){
                        $tag=$vdd.CreateElement($entry.Key)
                        $tag.InnerText=[string]$entry.Value
                        [void]$mode.AppendChild($tag)
                    }
                    [void]$list.AppendChild($mode)
                }
            }
            $vdd.Save($target)
        }
        $inf=Join-Path $driverRoot 'MttVDD.inf'
        & pnputil.exe /add-driver $inf | ForEach-Object { Write-ProgressLine $_ }
        if($LASTEXITCODE -notin 0,3010){throw 'Could not stage the virtual display driver.'}
        Add-Type -TypeDefinition (Get-Content -Raw -LiteralPath (Join-Path $AppDir 'VirtualMonitorDevice.cs.txt'))
        [VirtualMonitorDevice]::Register()
        & pnputil.exe /add-driver $inf /install | ForEach-Object { Write-ProgressLine $_ }
        if($LASTEXITCODE -notin 0,3010){throw 'Could not bind the virtual display driver.'}
    }
    $modeScript=Join-Path $AppDir 'DisplayMode.ps1'
    $result=(& powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File $modeScript 2>$null | Out-String)
    if($result -notmatch '\\\\\.\\DISPLAY\d+ is '){
        Add-Type -Namespace MayAiSetup -Name DisplayTopology -MemberDefinition '[DllImport("user32.dll")] public static extern int SetDisplayConfig(uint paths, IntPtr pathArray, uint modes, IntPtr modeArray, uint flags);'
        $status=[MayAiSetup.DisplayTopology]::SetDisplayConfig(0,[IntPtr]::Zero,0,[IntPtr]::Zero,0x84)
        if($status -ne 0){throw "Cannot activate extended topology: $status"}
        $result=(& powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File $modeScript 2>$null | Out-String)
    }
    $match=[regex]::Match($result,'(?m)(\\\\\.\\DISPLAY\d+) is ')
    if(!$match.Success){throw 'No active virtual display found.'}
    $screen=$match.Groups[1].Value
    & (Join-Path $AppDir 'DisplayPrimary.ps1') -DisplayName $screen -Apply
    Write-ProgressLine "Virtual display selected: $screen."
}
function Add-ScopedRule($Name,$Program,$Adapter,$PeerAddress,$Proto,$Ports) {
    $current=Get-NetFirewallRule -Name $Name -ErrorAction SilentlyContinue
    if($current){$current | Remove-NetFirewallRule}
    New-NetFirewallRule -Name $Name -DisplayName $Name -Direction Inbound -Action Allow -Profile Any -Program $Program -InterfaceAlias $Adapter -RemoteAddress $PeerAddress -Protocol $Proto -LocalPort $Ports | Out-Null
}
try {
    Set-Content -LiteralPath $progressLog -Value "Starting $Id $Version setup ($Role$(if($AppOnly){', app only'}))" -Encoding UTF8
    if(!(Get-Service Tailscale -ErrorAction SilentlyContinue)){
        $tsPackage=Get-Package 'tailscale-setup-1.106.4-amd64.msi' 'https://pkgs.tailscale.com/stable/tailscale-setup-1.106.4-amd64.msi' '9686848637e3f499532ef714bfe30709b15515f2b9a7173da95cc0ca549ac3ad'
        Install-Package $tsPackage 'TS_NOLAUNCH=1'
    }
    $tsExe=Join-Path $env:ProgramFiles 'Tailscale\tailscale.exe'
    $status=& $tsExe status --json | ConvertFrom-Json
    if($status.BackendState -ne 'Running'){
        Write-ProgressLine 'The private network requires one-time sign-in. Complete Tailscale sign-in, then retry setup.'
        $ui=Join-Path $env:ProgramFiles 'Tailscale\tailscale-ipn.exe'
        if(Test-Path -LiteralPath $ui){Start-Process -FilePath $ui -WindowStyle Hidden}
        exit 12
    }
    $self=($status.Self.TailscaleIPs | Where-Object {$_ -match '^100\.'} | Select-Object -First 1)
    if(!$self){throw 'This machine has no private IPv4 address.'}
    $adapter=(Get-NetIPAddress -AddressFamily IPv4 -IPAddress $self -ErrorAction Stop).InterfaceAlias
    $app=Join-Path $AppDir "$Id.exe"
    # The 0.4.x rule stays: it is scoped to the old exe and keeps a rollback working.
    Add-ScopedRule "$Id clipboard over Tailscale" $app $adapter '100.64.0.0/10' TCP 21421
    # Pairing password requests reach only the host app, only from the private network.
    if($Role -eq 'host'){Add-ScopedRule "$Id pairing over Tailscale" $app $adapter '100.64.0.0/10' TCP 21422}
    else{Get-NetFirewallRule -Name "$Id pairing over Tailscale" -ErrorAction SilentlyContinue | Remove-NetFirewallRule}

    if($Role -eq 'host' -and !$AppOnly) {
        if(!$UseCurrentDisplay){Prepare-Display}
        $sunRoot=Join-Path $env:ProgramFiles 'Sunshine'
        $sunExe=Join-Path $sunRoot 'sunshine.exe'
        $sunConf=Join-Path $sunRoot 'config\sunshine.conf'
        $tempRule="$Id Sunshine temporary firewall block"
        if(!(Get-NetFirewallRule -Name $tempRule -ErrorAction SilentlyContinue)){
            New-NetFirewallRule -Name $tempRule -DisplayName $tempRule -Direction Inbound -Action Block -Program $sunExe | Out-Null
        }
        if(!(Get-Service SunshineService -ErrorAction SilentlyContinue)){
            Write-ProgressLine 'Installing the signed host streaming engine.'
            $msi=Get-Package 'Sunshine-Windows-AMD64-installer.msi' 'https://github.com/SunshineStream/Sunshine/releases/download/v2026.914.233613/Sunshine-Windows-AMD64-installer.msi' '1d7fed8beecd5889dc7ff14cf9f42d6d38f37c3066c13c6c2a5f4e91847e0ccf'
            if(Test-Path -LiteralPath $sunConf) { Copy-Item -LiteralPath $sunConf -Destination (Join-Path $AppDir 'sunshine-before-install.conf') -Force }
            Install-Package $msi
        }
        $captureOutput=''
        if(!$UseCurrentDisplay){
            $virt=$null
            for($n=0;$n -lt 24 -and !$virt;$n++){
                $virt=Find-VirtualOutput
                if(!$virt){Start-Sleep -Seconds 2}
            }
            if(!$virt.device_id){throw 'Sunshine has not detected the virtual monitor.'}
            $captureOutput='{'+([guid]$virt.device_id).ToString()+'}'
        }
        $config=@(
            "output_name = $captureOutput"
            'dd_configuration_option = verify_only'
            'dd_resolution_option = disabled'
            'dd_refresh_rate_option = disabled'
            'capture = ddx'
            'upnp = disabled'
            'origin_web_ui_allowed = pc'
            'address_family = ipv4'
            'system_tray = disabled'
            'wan_encryption_mode = 2'
        )
        # Intel-only hosts: use Quick Sync directly with a faster preset than the default medium; measure before/after (PLAN-0.5.md).
        $gpus=@(Get-CimInstance Win32_VideoController | Where-Object { $_.Name -notmatch 'Virtual Display|Basic Display|Remote' } | ForEach-Object Name)
        if($gpus -and !($gpus | Where-Object { $_ -notmatch 'Intel' })){
            $config+='encoder = quicksync'
            $config+='qsv_preset = faster'
        }
        $keys=$config | ForEach-Object {($_ -split '=',2)[0].Trim()}
        $preserved=Get-Content -LiteralPath $sunConf -ErrorAction SilentlyContinue | Where-Object { (($_ -split '=',2)[0].Trim()) -notin ($keys + 'dd_manual_resolution') }
        if(Test-Path -LiteralPath $sunConf){ Copy-Item -LiteralPath $sunConf -Destination (Join-Path $AppDir ('sunshine.conf.before-'+(Get-Date -Format 'yyyyMMdd-HHmmss'))) }
        @($preserved)+$config | Set-Content -LiteralPath $sunConf -Encoding ASCII

        $engineCredential=Join-Path $AppDir 'engine-password.dpapi'
        if(!(Test-Path -LiteralPath $engineCredential)) {
            $rng=[Security.Cryptography.RandomNumberGenerator]::Create()
            try { $bytes=New-Object byte[] 32; $rng.GetBytes($bytes) } finally {$rng.Dispose()}
            $password=[BitConverter]::ToString($bytes).Replace('-','')
            $job=Start-Process -FilePath $sunExe -ArgumentList "--creds mayai-local $password" -WindowStyle Hidden -PassThru -Wait
            if($job.ExitCode -ne 0){throw 'Could not initialize local streaming administration.'}
            ConvertTo-SecureString $password -AsPlainText -Force | ConvertFrom-SecureString | Set-Content -LiteralPath $engineCredential -Encoding ASCII
        }

        $rules=Get-NetFirewallApplicationFilter | Where-Object {$_.Program -like '*\Sunshine\sunshine.exe'} | Get-NetFirewallRule -ErrorAction SilentlyContinue |
            Where-Object {$_.Enabled -eq 'True' -and $_.Direction -eq 'Inbound' -and $_.Action -eq 'Allow' -and $_.Name -notlike "$Id *" -and $_.Name -notlike "$LegacyId *"}
        if($rules){$rules | Disable-NetFirewallRule | Out-Null}
        & $tsExe set --unattended=true | Out-Null
        Restart-Service SunshineService
        for($n=0;$n -lt 32;$n++){
            if(Get-NetTCPConnection -State Listen -LocalPort 47990 -ErrorAction SilentlyContinue){break}
            Start-Sleep -Seconds 2
        }
        if(!(Get-NetTCPConnection -State Listen -LocalPort 47990 -ErrorAction SilentlyContinue)){throw 'The capture engine did not finish starting.'}
        Copy-Item -LiteralPath (Join-Path $sunRoot 'config\credentials\cacert.pem') -Destination (Join-Path $AppDir 'engine-certificate.pem') -Force
        Get-NetFirewallRule -Name "$LegacyId Sunshine TCP","$LegacyId Sunshine UDP","$LegacyId phone TCP","$LegacyId phone UDP" -ErrorAction SilentlyContinue | Remove-NetFirewallRule
        Set-Content -LiteralPath (Join-Path $AppDir 'display-source.txt') -Value $(if($UseCurrentDisplay){'current'}else{'virtual'}) -Encoding ASCII
        Get-NetFirewallRule -Name $tempRule | Remove-NetFirewallRule
        Write-ProgressLine 'Host ready. Paired video stays on the selected virtual display.'
    }
    Set-Content -LiteralPath (Join-Path $AppDir 'role.txt') -Value $Role -Encoding ASCII
    # Start in the tray at sign-in on every machine (clipboard needs both sides running); retire the 0.4.x entry.
    # The controlled computer runs with administrator rights through two scheduled tasks (no UAC prompt):
    # "<Id>" at sign-in in the tray and "<Id> Open" to open the window; the app hands over to them when started otherwise.
    $run='HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
    if($Role -eq 'host') {
        $user=[Security.Principal.WindowsIdentity]::GetCurrent().Name
        $principal=New-ScheduledTaskPrincipal -UserId $user -LogonType Interactive -RunLevel Highest
        $settings=New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit ([TimeSpan]::Zero) -MultipleInstances IgnoreNew
        Register-ScheduledTask -TaskName $Id -Action (New-ScheduledTaskAction -Execute $app -Argument '--background' -WorkingDirectory $AppDir) -Trigger (New-ScheduledTaskTrigger -AtLogOn -User $user) -Principal $principal -Settings $settings -Force | Out-Null
        $settings.MultipleInstances='Parallel'
        Register-ScheduledTask -TaskName "$Id Open" -Action (New-ScheduledTaskAction -Execute $app -WorkingDirectory $AppDir) -Principal $principal -Settings $settings -Force | Out-Null
        if(Get-ItemProperty -LiteralPath $run -Name $Id -ErrorAction SilentlyContinue){Remove-ItemProperty -LiteralPath $run -Name $Id}
    } else {
        Get-ScheduledTask -TaskName $Id,"$Id Open" -ErrorAction SilentlyContinue | Unregister-ScheduledTask -Confirm:$false
        Set-ItemProperty -LiteralPath $run -Name $Id -Value ('"'+$app+'" --background')
    }
    if(Get-ItemProperty -LiteralPath $run -Name $LegacyId -ErrorAction SilentlyContinue){Remove-ItemProperty -LiteralPath $run -Name $LegacyId}
    $menu=[Environment]::GetFolderPath('Programs')
    $shell=New-Object -ComObject WScript.Shell
    $oldShortcut=Join-Path $menu "$LegacyName.lnk"
    if(Test-Path -LiteralPath $oldShortcut){Remove-Item -LiteralPath $oldShortcut}
    $shortcut=$shell.CreateShortcut((Join-Path $menu "$Name.lnk"))
    $shortcut.TargetPath=$app
    $shortcut.WorkingDirectory=$AppDir
    $shortcut.Save()
    $oldKey="HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\$LegacyId"
    if(Test-Path -LiteralPath $oldKey){Remove-Item -LiteralPath $oldKey}
    $uninstallKey="HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\$Id"
    New-Item -Path $uninstallKey -Force | Out-Null
    New-ItemProperty -LiteralPath $uninstallKey -Name DisplayName -Value $Name -PropertyType String -Force | Out-Null
    New-ItemProperty -LiteralPath $uninstallKey -Name DisplayVersion -Value $Version -PropertyType String -Force | Out-Null
    New-ItemProperty -LiteralPath $uninstallKey -Name DisplayIcon -Value "$app,0" -PropertyType String -Force | Out-Null
    New-ItemProperty -LiteralPath $uninstallKey -Name InstallLocation -Value $AppDir -PropertyType String -Force | Out-Null
    New-ItemProperty -LiteralPath $uninstallKey -Name UninstallString -Value ('"'+$app+'" --uninstall') -PropertyType String -Force | Out-Null
    New-ItemProperty -LiteralPath $uninstallKey -Name NoModify -Value 1 -PropertyType DWord -Force | Out-Null
    New-ItemProperty -LiteralPath $uninstallKey -Name NoRepair -Value 1 -PropertyType DWord -Force | Out-Null
    Write-ProgressLine 'Installation complete.'
    exit 0
} catch {
    Write-ProgressLine ('SETUP ERROR: '+$_.Exception.Message)
    exit 1
}
