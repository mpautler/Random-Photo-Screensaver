# Database diagnostic script
# Run this to see what's in your settings database

$dbPath = "C:\ProgramData\Random Photo Screensaver\settings.sqlite"

if (-not (Test-Path $dbPath)) {
	Write-Host "Database not found at: $dbPath" -ForegroundColor Red
	exit
}

Write-Host "Database found at: $dbPath" -ForegroundColor Green
Write-Host "File size: $((Get-Item $dbPath).Length) bytes" -ForegroundColor Cyan
Write-Host ""

# Load SQLite assembly
Add-Type -Path "RPS 5\bin\Debug\net10.0-windows\System.Data.SQLite.dll"

try {
	$connectionString = "Data Source=$dbPath;Version=3;"
	$connection = New-Object System.Data.SQLite.SQLiteConnection($connectionString)
	$connection.Open()

	Write-Host "Database opened successfully" -ForegroundColor Green
	Write-Host ""

	# Get schema info
	Write-Host "=== Tables ===" -ForegroundColor Cyan
	$command = $connection.CreateCommand()
	$command.CommandText = "SELECT name FROM sqlite_master WHERE type='table' ORDER BY name"
	$reader = $command.ExecuteReader()
	while ($reader.Read()) {
		Write-Host "  - $($reader.GetString(0))"
	}
	$reader.Close()
	Write-Host ""

	# Get Setting table info
	Write-Host "=== Setting Table Schema ===" -ForegroundColor Cyan
	$command = $connection.CreateCommand()
	$command.CommandText = "PRAGMA table_info(Setting)"
	$reader = $command.ExecuteReader()
	while ($reader.Read()) {
		$colName = $reader.GetString(1)
		$colType = $reader.GetString(2)
		$notNull = $reader.GetInt32(3)
		Write-Host "  Column: $colName, Type: $colType, NotNull: $notNull"
	}
	$reader.Close()
	Write-Host ""

	# Get all settings
	Write-Host "=== Settings Data ===" -ForegroundColor Cyan
	$command = $connection.CreateCommand()
	$command.CommandText = "SELECT key, value, typeof(key), typeof(value) FROM Setting ORDER BY key"
	$reader = $command.ExecuteReader()

	$rowCount = 0
	while ($reader.Read()) {
		$key = if ($reader.IsDBNull(0)) { "<NULL>" } else { $reader.GetValue(0) }
		$value = if ($reader.IsDBNull(1)) { "<NULL>" } else { $reader.GetValue(1) }
		$keyType = $reader.GetString(2)
		$valueType = $reader.GetString(3)

		$keyDisplay = if ($key.ToString().Length -gt 50) { $key.ToString().Substring(0, 47) + "..." } else { $key }
		$valueDisplay = if ($value.ToString().Length -gt 50) { $value.ToString().Substring(0, 47) + "..." } else { $value }

		Write-Host "  [$keyType] $keyDisplay = [$valueType] $valueDisplay"
		$rowCount++
	}
	$reader.Close()

	Write-Host ""
	Write-Host "Total settings: $rowCount" -ForegroundColor Green

	$connection.Close()

} catch {
	Write-Host "ERROR: $_" -ForegroundColor Red
	Write-Host $_.Exception.GetType().FullName -ForegroundColor Red
}
