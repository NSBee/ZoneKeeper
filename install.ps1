# Installs ZoneKeeper for you, or brings it up to date. No administrator needed.
# It downloads the latest release from GitHub, checks that the file is the published one, and lets ZoneKeeper install itself.
# To remove it: Windows Settings > Apps > Installed apps > ZoneKeeper > Uninstall.
& {
    $ErrorActionPreference = 'Stop'; $ProgressPreference = 'SilentlyContinue'   # the progress bar makes old PowerShell very slow
    $repo = 'NSBee/ZoneKeeper'
    [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor 3072   # TLS 1.2
    $release = Invoke-RestMethod "https://api.github.com/repos/$repo/releases/latest" -UserAgent 'ZoneKeeper'
    $asset = $release.assets | Where-Object name -eq 'ZoneKeeper.exe'
    if (-not $asset.digest) { throw 'The latest release has no ZoneKeeper.exe that can be checked.' }
    $file = Join-Path ([IO.Path]::GetTempPath()) "ZoneKeeper-$([guid]::NewGuid().ToString('N')).exe"
    try {
        Write-Host "Downloading ZoneKeeper $($release.tag_name)..."
        Invoke-WebRequest $asset.browser_download_url -OutFile $file -UseBasicParsing -UserAgent 'ZoneKeeper'
        if ("sha256:$((Get-FileHash $file -Algorithm SHA256).Hash)" -ne $asset.digest) { throw 'The download is not the published file, so nothing was installed.' }
        $done = Start-Process $file -ArgumentList '--install' -Wait -PassThru
        if ($done.ExitCode) { throw 'ZoneKeeper could not be installed.' }
        Write-Host 'ZoneKeeper is installed and running. You find it in the system tray and in the Start menu.'
    }
    finally { Remove-Item $file -Force -ErrorAction SilentlyContinue }
}
