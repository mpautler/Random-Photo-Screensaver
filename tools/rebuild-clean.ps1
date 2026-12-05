# Clean and rebuild script
# Run this if you get DLL lock errors

Write-Host "Cleaning build artifacts..." -ForegroundColor Cyan
Remove-Item -Path "RPS 4\bin" -Recurse -Force -ErrorAction SilentlyContinue
Remove-Item -Path "RPS 4\obj" -Recurse -Force -ErrorAction SilentlyContinue
Remove-Item -Path "RPS.Tests\bin" -Recurse -Force -ErrorAction SilentlyContinue
Remove-Item -Path "RPS.Tests\obj" -Recurse -Force -ErrorAction SilentlyContinue

Write-Host "Restoring packages..." -ForegroundColor Cyan
dotnet restore

Write-Host "Building solution..." -ForegroundColor Cyan
dotnet build

Write-Host ""
Write-Host "Checking for SQLite DLLs in output..." -ForegroundColor Cyan
$outputPath = "RPS 4\bin\Debug\net10.0-windows"
if (Test-Path $outputPath) {
	$sqliteDlls = Get-ChildItem -Path $outputPath -Filter "*.dll" | Where-Object { $_.Name -like "*sqlite*" -or $_.Name -like "*interop*" }
	if ($sqliteDlls) {
		Write-Host "Found SQLite DLLs:" -ForegroundColor Green
		$sqliteDlls | ForEach-Object {
			$version = "N/A"
			try {
				$asm = [System.Reflection.AssemblyName]::GetAssemblyName($_.FullName)
				$version = $asm.Version
			} catch {
				# Native DLLs can't be loaded this way
			}
			Write-Host "  - $($_.Name) ($($_.Length) bytes) - Version: $version" -ForegroundColor White
		}
	} else {
		Write-Host "WARNING: No SQLite DLLs found!" -ForegroundColor Red
	}
} else {
	Write-Host "ERROR: Output path not found: $outputPath" -ForegroundColor Red
}

Write-Host ""
Write-Host "Done! If build was successful, you can now run the application." -ForegroundColor Green
