<#
.SYNOPSIS
Installs, updates or removes the server edition of the OpenAudible Book Organizer on Windows.

.DESCRIPTION
    irm https://github.com/orbitalteapot/OpenAudible-BookOrganizer/releases/latest/download/install.ps1 | iex

or, with options:

    & ([scriptblock]::Create((irm https://github.com/orbitalteapot/OpenAudible-BookOrganizer/releases/latest/download/install.ps1))) -Service

It downloads the release's setup over HTTPS, checks it against the release's SHA256SUMS.txt, and runs
it. That catches a damaged or swapped download; it cannot tell whether the release itself is honest.
Windows asks for permission before the setup changes anything. Audiobook folders are never touched, and
the web page can only be opened on this computer.

The desktop edition, with a window of its own, is a separate download on the releases page.

For this project's own tests, the BOOK_ORGANIZER_TEST_RELEASES environment variable replaces the address
the releases are taken from. It has to be HTTPS, or a server on this computer. Nobody else has a reason
to set it.

.PARAMETER Service
Run it in the background as a Windows service, starting with the computer.

.PARAMETER NoService
Do not, and remove the service if there is one.

.PARAMETER Version
This version instead of the latest release, such as 4.0.0.

.PARAMETER Yes
Ask nothing. Without -Service or -NoService, the service stays as it is, or is not set up.

.PARAMETER Uninstall
Remove it. Settings and history stay.

.PARAMETER DeleteSettings
With -Uninstall: delete the settings and the history as well.
#>
param(
    [switch] $Service,
    [switch] $NoService,
    [string] $Version,
    [switch] $Yes,
    [switch] $Uninstall,
    [switch] $DeleteSettings
)

# Only definitions until the last line, so that a download cut short does nothing at all. Errors are
# thrown and nothing here says "exit", which would close the window of whoever pipes this into iex.

function Get-ReleaseAddress {
    $address = $env:BOOK_ORGANIZER_TEST_RELEASES
    if (-not $address) { return 'https://github.com/orbitalteapot/OpenAudible-BookOrganizer/releases' }

    if (-not (Test-AllowedAddress ([uri] $address))) {
        throw 'BOOK_ORGANIZER_TEST_RELEASES has to start with https:// or http://127.0.0.1:'
    }
    Write-Warning "This is a test. Downloading from $address, not from the project's releases."
    return $address
}

# HTTPS, or for the tests a server on this computer, which nobody can get in between.
function Test-AllowedAddress([uri] $Address) {
    return $Address.Scheme -eq 'https' -or
        ($env:BOOK_ORGANIZER_TEST_RELEASES -and $Address.Scheme -eq 'http' -and $Address.Host -eq '127.0.0.1')
}

# Follows redirects itself: Windows PowerShell would also follow one from HTTPS to HTTP.
function Save-Download([uri] $Address, [string] $File) {
    Add-Type -AssemblyName System.Net.Http
    $handler = New-Object System.Net.Http.HttpClientHandler
    $handler.AllowAutoRedirect = $false
    $client = New-Object System.Net.Http.HttpClient $handler
    $client.Timeout = [timespan]::FromMinutes(30)
    try {
        foreach ($hop in 0..5) {
            if (-not (Test-AllowedAddress $Address)) { throw "The download was sent on to an address that is not HTTPS: $Address" }
            $response = $client.GetAsync($Address, [System.Net.Http.HttpCompletionOption]::ResponseHeadersRead).GetAwaiter().GetResult()
            try {
                if ([int] $response.StatusCode -in 301, 302, 303, 307, 308) {
                    $Address = New-Object uri $Address, $response.Headers.Location
                    continue
                }
                if (-not $response.IsSuccessStatusCode) { throw "$Address answered $([int] $response.StatusCode)." }

                $output = [System.IO.File]::Create($File)
                try { $response.Content.CopyToAsync($output).GetAwaiter().GetResult() | Out-Null }
                finally { $output.Dispose() }
                return
            }
            finally { $response.Dispose() }
        }
        throw 'The download was sent on too many times.'
    }
    finally { $client.Dispose() }
}

# The setup in a release's list of checksums: its name, version and checksum.
function Find-Setup([string[]] $Checksums) {
    $found = @(foreach ($line in $Checksums) {
            if ($line -cmatch '^([0-9a-f]{64}) [ *](book-organizer-([0-9]+\.[0-9]+\.[0-9]+(?:-[0-9A-Za-z][0-9A-Za-z.-]*)?)-windows-x64-setup\.exe)$') {
                [pscustomobject] @{ Name = $Matches[2]; Version = $Matches[3]; Checksum = $Matches[1] }
            }
        })
    if ($found.Count -ne 1) { throw 'This release has no setup for Windows.' }
    return $found[0]
}

# What the setup wrote down about itself, or nothing when it is not installed. Read through the 64-bit
# registry, which a 32-bit PowerShell would not see by itself.
function Get-Installed {
    $registry = [Microsoft.Win32.RegistryKey]::OpenBaseKey('LocalMachine', 'Registry64')
    try {
        $key = $registry.OpenSubKey('SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\BookOrganizerServer')
        if (-not $key) { return $null }
        try { return [pscustomobject] @{ Version = $key.GetValue('DisplayVersion'); Folder = $key.GetValue('InstallLocation') } }
        finally { $key.Dispose() }
    }
    finally { $registry.Dispose() }
}

function Test-Later([string] $Version, [string] $Other) {
    return [version] $Version.Split('-')[0] -gt [version] $Other.Split('-')[0]
}

function Start-AsAdministrator([string] $File, [string[]] $Arguments) {
    Write-Host 'Windows now asks whether it may change this computer.'
    try { return (Start-Process -FilePath $File -ArgumentList $Arguments -Verb RunAs -Wait -PassThru).ExitCode }
    catch { throw "Nothing was changed: $($_.Exception.Message)" }
}

function Install-Server {
    param([switch] $Service, [switch] $NoService, [string] $Version, [switch] $Yes)

    if (-not [Environment]::Is64BitOperatingSystem) { throw 'This needs a 64-bit Windows.' }
    if ($Service -and $NoService) { throw 'Choose -Service or -NoService, not both.' }
    if ($Version -and $Version -cnotmatch '^[0-9]+\.[0-9]+\.[0-9]+(-[0-9A-Za-z][0-9A-Za-z.-]*)?$') {
        throw "`"$Version`" is not a version. Use one like 4.0.0."
    }

    # Windows PowerShell on an older Windows leaves this out, and GitHub takes nothing less.
    [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12

    $releases = Get-ReleaseAddress
    $installed = Get-Installed
    $work = Join-Path ([System.IO.Path]::GetTempPath()) ('book-organizer-' + [guid]::NewGuid())
    New-Item -ItemType Directory -Path $work | Out-Null
    try {
        # The checksums of a release name its files, and those carry the version.
        $folder = if ($Version) { "$releases/download/$Version" } else { "$releases/latest/download" }
        $list = Join-Path $work 'SHA256SUMS.txt'
        Save-Download "$folder/SHA256SUMS.txt" $list
        $setup = Find-Setup ([System.IO.File]::ReadAllLines($list))
        if ($Version -and $setup.Version -cne $Version) { throw "Asked for version $Version, but the release holds $($setup.Version)." }

        if ($installed -and -not $Version -and (Test-Later $installed.Version $setup.Version)) {
            Write-Host "Version $($installed.Version) is installed, which is newer than the latest release ($($setup.Version)). Nothing to do."
            return
        }
        if ($installed -and $installed.Version -ceq $setup.Version -and -not $Service -and -not $NoService) {
            Write-Host "Version $($setup.Version) is already installed. Nothing to do."
            return
        }

        if (-not $installed -and -not $Yes -and -not $Service -and -not $NoService) {
            $answer = Read-Host 'Run it in the background, starting with Windows? (Y/n)'
            $Service = $answer -notmatch '^\s*n'
        }

        Write-Host "Downloading $($setup.Name)"
        $file = Join-Path $work $setup.Name
        Save-Download "$releases/download/$($setup.Version)/$($setup.Name)" $file
        $actual = (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash
        if ($actual -ne $setup.Checksum) {
            throw 'The download is damaged: its checksum is not the one in the release. Nothing was changed; try again.'
        }
        Write-Host 'Checksum is right'

        $arguments = @('/S')
        if ($Service) { $arguments += '/SERVICE=1' }
        if ($NoService) { $arguments += '/SERVICE=0' }
        switch (Start-AsAdministrator $file $arguments) {
            0 { Write-Host "Version $($setup.Version) is installed." }
            3 { throw 'The Book Organizer is running. Close the window it runs in, then try again.' }
            4 { throw 'It is installed, but its service did not start. Does another program, or another Book Organizer, already use port 5123? The Windows Event Viewer may say more.' }
            default { throw "The setup ended with code $_." }
        }
    }
    finally { Remove-Item -LiteralPath $work -Recurse -Force }

    if ($Service -or (Get-Service -Name BookOrganizer -ErrorAction SilentlyContinue)) {
        Write-Host 'Open http://127.0.0.1:5123 on this computer.'
        Write-Host 'How to let it reach your audiobooks: "Read me" under Book Organizer Server in the Start menu.'
    }
    else {
        Write-Host 'Start it from the Start menu, or type "book-organizer help" in a new window.'
    }
}

function Uninstall-Server {
    param([switch] $DeleteSettings)

    $installed = Get-Installed
    if (-not $installed) { throw 'The server edition is not installed.' }

    $arguments = @('/S')
    if ($DeleteSettings) { $arguments += '/DELETESETTINGS' }
    Start-AsAdministrator (Join-Path $installed.Folder 'uninstall.exe') $arguments | Out-Null

    # The uninstaller goes on from a copy of itself, as it cannot delete the file it runs from.
    foreach ($attempt in 1..120) {
        if (-not (Get-Installed)) {
            Write-Host 'Removed. Your audiobooks were not touched.'
            if (-not $DeleteSettings) { Write-Host 'The settings and the history of the service are still in C:\ProgramData\Book Organizer.' }
            return
        }
        Start-Sleep -Milliseconds 500
    }
    throw 'It could not be removed. Is the Book Organizer still running? Close the window it runs in, then try again.'
}

function Invoke-BookOrganizerInstall {
    param([switch] $Service, [switch] $NoService, [string] $Version, [switch] $Yes, [switch] $Uninstall, [switch] $DeleteSettings)

    $ErrorActionPreference = 'Stop'
    if ($env:OS -ne 'Windows_NT') { throw 'This is for Windows. On macOS and Linux, use install.sh.' }
    if ($DeleteSettings -and -not $Uninstall) { throw '-DeleteSettings only goes with -Uninstall.' }

    if ($Uninstall) { Uninstall-Server -DeleteSettings:$DeleteSettings }
    else { Install-Server -Service:$Service -NoService:$NoService -Version $Version -Yes:$Yes }
}

# The braces make this one command: cut short anywhere, it is an error instead of a different command.
& { Invoke-BookOrganizerInstall -Service:$Service -NoService:$NoService -Version $Version -Yes:$Yes -Uninstall:$Uninstall -DeleteSettings:$DeleteSettings }
