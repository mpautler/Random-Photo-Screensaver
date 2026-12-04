# Sets the version Windows Installer compares for one file in a built MSI (File table, Version column).
# Used for vendor\exiftool.exe: the original installer's copy is version 9.7.2.0, the current ExifTool launcher is 1.6,
# so without this an upgrade would keep the old file. WiX always writes the file's real version, hence this step.
param(
    [Parameter(Mandatory)] [string]$Msi,
    [Parameter(Mandatory)] [string]$FileId,
    [Parameter(Mandatory)] [string]$Version
)
$ErrorActionPreference = 'Stop'
$installer = New-Object -ComObject WindowsInstaller.Installer
$db = $installer.OpenDatabase($Msi, 1)  # msiOpenDatabaseModeTransact
try {
    $view = $db.OpenView("UPDATE ``File`` SET ``Version`` = '$Version' WHERE ``File`` = '$FileId'")
    $view.Execute()
    $view.Close()
    $check = $db.OpenView("SELECT ``Version`` FROM ``File`` WHERE ``File`` = '$FileId'")
    $check.Execute()
    $record = $check.Fetch()
    if (-not $record -or $record.StringData(1) -ne $Version) { throw "File '$FileId' not found in $Msi" }
    $check.Close()
    $db.Commit()
    Write-Host "$FileId version set to $Version"
} finally {
    [Runtime.InteropServices.Marshal]::ReleaseComObject($db) | Out-Null
}
