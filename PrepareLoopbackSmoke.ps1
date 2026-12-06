param([ValidateSet('prepare','start','stop')][string]$Action)
$ErrorActionPreference='Stop'
$root=Join-Path $PSScriptRoot 'loopback-smoke'
$engine=Join-Path $root 'host'
$client=Join-Path $root 'client'
$server=Join-Path $engine 'sunshine.exe'
$pidFile=Join-Path $root 'sunshine.pid'
if($Action -eq 'prepare') {
    foreach($port in 58984,58989,58990,59010) {
        if(Get-NetTCPConnection -LocalPort $port -State Listen -ErrorAction SilentlyContinue){throw "Loopback test port unavailable: $port"}
    }
    if(Test-Path -LiteralPath $root){throw 'Test directory already exists; preserve its prior logs, then use a fresh copy.'}
    New-Item -ItemType Directory -Path $engine,$client,(Join-Path $engine 'config') -Force | Out-Null
    $installed=Join-Path $env:ProgramFiles 'Sunshine'
    foreach($item in 'sunshine.exe','zlib1.dll','assets'){Copy-Item -LiteralPath (Join-Path $installed $item) -Destination $engine -Recurse}
    $app=Join-Path $PSScriptRoot 'MayAiRemote.exe'
    if(!(Test-Path -LiteralPath $app)){throw 'Run Build.ps1 before preparing the loopback test.'}
    $video=Join-Path $root 'video-package'
    $prepare=Start-Process -FilePath $app -ArgumentList ('--prepare-video "'+$video+'"') -WindowStyle Hidden -PassThru -Wait
    if($prepare.ExitCode -ne 0){throw 'Could not prepare the verified Moonlight package.'}
    $source=Join-Path $video 'Moonlight-6.2.0'
    Get-ChildItem -LiteralPath $source -Force | Where-Object Name -ne 'Moonlight Game Streaming Project' | Copy-Item -Destination $client -Recurse
    $id=(Select-String -LiteralPath (Join-Path $installed 'config\sunshine.conf') -Pattern '^\s*output_name\s*=\s*(\{[a-fA-F0-9-]{36}\})\s*$' | Select-Object -First 1).Matches.Groups[1].Value
    if(!$id){throw 'No pinned virtual display on the production engine.'}
    @(
      'port = 58989'
      'bind_address = 127.0.0.1'
      'address_family = ipv4'
      'origin_web_ui_allowed = pc'
      'upnp = disabled'
      'system_tray = disabled'
      'capture = ddx'
      "output_name = $id"
      'dd_configuration_option = disabled'
      'controller = disabled'
      'stream_audio = disabled'
      'install_steam_audio_drivers = disabled'
    ) | Set-Content -LiteralPath (Join-Path $engine 'config\sunshine.conf') -Encoding Ascii
    '{"env":{},"apps":[{"name":"Desktop"}]}' | Set-Content -LiteralPath (Join-Path $engine 'config\apps.json') -Encoding ascii
    $rng=[Security.Cryptography.RandomNumberGenerator]::Create()
    try { $bytes=New-Object byte[] 32; $rng.GetBytes($bytes) } finally {$rng.Dispose()}
    $password=[BitConverter]::ToString($bytes).Replace('-','')
    $job=Start-Process -FilePath $server -WorkingDirectory $engine -ArgumentList "--creds mayai-smoke $password" -WindowStyle Hidden -PassThru -Wait
    if($job.ExitCode -ne 0){throw 'Loopback engine refused its temporary credential.'}
    ConvertTo-SecureString $password -AsPlainText -Force | ConvertFrom-SecureString | Set-Content -LiteralPath (Join-Path $root 'password.dpapi') -Encoding ascii
    Write-Output 'Prepared an isolated, separately credentialed client and host.'
    exit 0
}
if($Action -eq 'start') {
    if(Test-Path -LiteralPath $pidFile){throw 'Test host already has a PID file.'}
    $job=Start-Process -FilePath $server -WorkingDirectory $engine -WindowStyle Hidden -PassThru
    Set-Content -LiteralPath $pidFile -Value $job.Id -Encoding ascii
    try {
        for($i=0;$i -lt 40;$i++){
            $job.Refresh()
            if($job.HasExited){throw "Loopback test engine exited: $($job.ExitCode)"}
            $sockets=@(Get-NetTCPConnection -OwningProcess $job.Id -State Listen -ErrorAction SilentlyContinue)
            if($sockets | Where-Object LocalAddress -ne '127.0.0.1'){throw 'Unexpected non-loopback test listener.'}
            if($sockets | Where-Object LocalPort -eq 58990){
                $sockets | Select-Object LocalAddress,LocalPort | Format-Table
                Write-Output "Loopback host ready (PID $($job.Id))."
                exit 0
            }
            Start-Sleep -Seconds 1
        }
        throw 'The loopback configuration API did not start.'
    } finally {
        if($job.HasExited){ Remove-Item -LiteralPath $pidFile -ErrorAction SilentlyContinue }
    }
}
if(Test-Path -LiteralPath $pidFile) {
    $id=[int](Get-Content -LiteralPath $pidFile -Raw)
    $proc=Get-CimInstance Win32_Process -Filter "ProcessId=$id" -ErrorAction SilentlyContinue
    if($proc -and $proc.ExecutablePath -eq $server){Stop-Process -Id $id}
    Remove-Item -LiteralPath $pidFile
}
