<#
.SYNOPSIS
Installs, updates and removes the server edition on this computer with install.ps1, from a made-up
release, and checks what that leaves behind.

.DESCRIPTION
Meant for a build machine that is thrown away afterwards: it changes the PATH, services and Program
Files. Needs an administrator and Python.

.PARAMETER Setup
The setup, as packaging/build-server-packages.sh made it: book-organizer-X.Y.Z-windows-x64-setup.exe
#>
param([Parameter(Mandatory)][string] $Setup)

$ErrorActionPreference = 'Stop'
# Not $setup: names are the same in any case, and that one only holds text.
$file = Get-Item $Setup
$version = $file.Name -replace '^book-organizer-(.*)-windows-x64-setup\.exe$', '$1'
$script = Join-Path $PSScriptRoot '..\..\install.ps1'
$program = 'C:\Program Files\Book Organizer Server'
$data = 'C:\ProgramData\Book Organizer'
$page = 'http://127.0.0.1:5123'
$work = Join-Path $env:TEMP 'book-organizer-test'

function Assert([bool] $Condition, [string] $What) {
    if (-not $Condition) { throw "FAILED: $What" }
    Write-Host "ok: $What"
}

function Get-MachinePath {
    $key = [Microsoft.Win32.Registry]::LocalMachine.OpenSubKey('SYSTEM\CurrentControlSet\Control\Session Manager\Environment')
    return "$($key.GetValueKind('Path')) $($key.GetValue('Path', '', 'DoNotExpandEnvironmentNames'))"
}

function Wait-Healthy {
    foreach ($attempt in 1..60) {
        try { if ((Invoke-RestMethod "$page/api/health").status -eq 'ok') { return } } catch { Start-Sleep -Milliseconds 500 }
    }
    Get-WinEvent -LogName Application -MaxEvents 20 | Format-List TimeCreated, ProviderName, Message | Out-Host
    throw 'FAILED: the service does not answer'
}

$release = Join-Path $work "releases\download\$version"
$latest = Join-Path $work 'releases\latest\download'
New-Item -ItemType Directory -Force $release, $latest | Out-Null
Copy-Item $file.FullName $release
$listed = "$((Get-FileHash $file.FullName).Hash.ToLower())  $($file.Name)"
Set-Content "$latest\SHA256SUMS.txt" $listed -Encoding ascii
Copy-Item "$latest\SHA256SUMS.txt" $release

$server = Start-Process python -ArgumentList '-m', 'http.server', '--bind', '127.0.0.1', '--directory', "$work\releases", '8099' -PassThru -WindowStyle Hidden
$env:BOOK_ORGANIZER_TEST_RELEASES = 'http://127.0.0.1:8099'
try {
    foreach ($attempt in 1..40) {
        try { Invoke-WebRequest "$env:BOOK_ORGANIZER_TEST_RELEASES/latest/download/SHA256SUMS.txt" -UseBasicParsing | Out-Null; break }
        catch { Start-Sleep -Milliseconds 250 }
    }
    $pathBefore = Get-MachinePath

    # Not the file the release lists.
    Set-Content "$latest\SHA256SUMS.txt" "$('0' * 64)  $($file.Name)" -Encoding ascii
    $refusal = ''
    try { & $script -Service -Yes } catch { $refusal = "$_" }
    Assert ($refusal -like '*checksum*') 'a file other than the one the release lists is refused'
    Assert (-not (Test-Path $program)) 'and not run'
    Set-Content "$latest\SHA256SUMS.txt" $listed -Encoding ascii

    & $script -Service -Yes
    Wait-Healthy
    Assert ((& "$program\book-organizer.exe" version) -like "*$version*") 'it is installed'
    $service = Get-CimInstance Win32_Service -Filter "Name='BookOrganizer'"
    Assert ($service.StartName -eq 'NT SERVICE\BookOrganizer') 'the service has an account of its own'
    Assert ($service.StartMode -eq 'Auto') 'and starts with Windows'
    Assert ($service.PathName -like "`"$program\book-organizer.exe`" serve *") 'its program is written in quotes'
    Assert ((Invoke-WebRequest $page -UseBasicParsing).Content -like '*<div id="root"*') 'the web page is served'
    $open = @(Get-NetTCPConnection -LocalPort 5123 -State Listen | Where-Object LocalAddress -NotIn '127.0.0.1', '::1')
    Assert ($open.Count -eq 0) 'only this computer can open it'
    Assert ((Get-MachinePath) -ceq "$pathBefore;$program") 'the PATH has one folder more, and is otherwise as it was'
    $others = (Get-Acl $data).Access | Where-Object { $_.IdentityReference -notmatch 'SYSTEM|Administrators|BookOrganizer' }
    Assert (-not $others) 'only the service and administrators can read its settings'

    Invoke-RestMethod "$page/api/settings" -Method Put -ContentType application/json -Body '{"copySpeed":"gentle"}' | Out-Null
    Assert (Test-Path "$data\settings.json") 'the service saves its settings'

    Set-Content "$program\notes.txt" 'mine'
    & $script -Service -Yes
    Wait-Healthy
    Assert ((Invoke-RestMethod "$page/api/settings").copySpeed -eq 'gentle') 'installing over it keeps the settings'
    Assert ((Get-MachinePath) -ceq "$pathBefore;$program") 'and the PATH'

    & $script -Uninstall
    Assert (-not (Get-Service BookOrganizer -ErrorAction SilentlyContinue)) 'the service is removed'
    Assert ((Get-ChildItem $program -Recurse -File).Name -join ',' -eq 'notes.txt') "and every file but somebody else's"
    Assert ((Get-MachinePath) -ceq $pathBefore) 'the PATH is what it was'
    Assert (Test-Path "$data\settings.json") 'the settings stay'

    & $script -NoService -Yes
    Assert (-not (Get-Service BookOrganizer -ErrorAction SilentlyContinue)) 'it can be installed without the service'

    # From another folder, as the setup only replaces a program that is not running.
    Copy-Item $program "$work\copy" -Recurse
    $other = Start-Process "$work\copy\book-organizer.exe" -ArgumentList 'serve', '--data', "$work\other" -PassThru -WindowStyle Hidden
    try {
        Wait-Healthy
        $refusal = ''
        try { & $script -Service -Yes } catch { $refusal = "$_" }
        Assert ($refusal -like '*port 5123*') 'a port another one has is reported'
        Assert ((Get-Service BookOrganizer).Status -eq 'Stopped') 'and the service is not left trying'
    }
    finally { Stop-Process $other -Force }
    $other.WaitForExit()

    & $script -Uninstall -DeleteSettings
    foreach ($attempt in 1..20) { if (Test-Path $data) { Start-Sleep -Milliseconds 250 } }
    Assert (-not (Test-Path $data)) 'the settings are deleted when asked'
}
finally {
    Stop-Process $server -Force
    $env:BOOK_ORGANIZER_TEST_RELEASES = $null
}
