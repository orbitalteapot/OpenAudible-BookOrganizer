# Adds a folder to, or removes it from, the PATH of everybody on this computer. Run by the setup and
# the uninstaller.
#
# Works on the registry value itself: the ordinary .NET and PowerShell ways hand out a PATH with its
# %variables% already filled in, and writing that back would fix them to today's values.
param(
    [Parameter(Mandatory)][ValidateSet('add', 'remove')][string] $Action,
    [Parameter(Mandatory)][string] $Folder
)

$ErrorActionPreference = 'Stop'

function Get-ChangedPath([string] $Current, [string] $Action, [string] $Folder) {
    $wanted = $Folder.TrimEnd('\')
    $isIt = { $_.Trim().Trim('"').TrimEnd('\') -eq $wanted }
    $entries = $Current.Split(';')
    $present = @($entries | Where-Object $isIt).Count -gt 0

    if ($Action -eq 'add') {
        if ($present) { return $Current }
        return $Current.TrimEnd(';') + ';' + $wanted
    }

    if (-not $present) { return $Current }
    return @($entries | Where-Object { -not (& $isIt) }) -join ';'
}

$key = [Microsoft.Win32.Registry]::LocalMachine.OpenSubKey(
    'SYSTEM\CurrentControlSet\Control\Session Manager\Environment', $true)
try {
    $current = [string] $key.GetValue('Path', '', 'DoNotExpandEnvironmentNames')
    # Every Windows has one. Not finding it means it could not be read, and is no reason to write.
    if (-not $current) { throw 'The PATH could not be read.' }

    $changed = Get-ChangedPath $current $Action $Folder
    if ($changed -cne $current) {
        $key.SetValue('Path', $changed, $key.GetValueKind('Path'))
    }
}
finally {
    $key.Dispose()
}
