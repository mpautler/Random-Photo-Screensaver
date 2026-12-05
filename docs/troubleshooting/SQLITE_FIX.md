# SQLite Native Dependency Fix

## Problem
The application was failing at startup with:
```
System.DllNotFoundException: Unable to load DLL 'e_sqlite3' or one of its dependencies
```

This occurred when `Config.connectToDB()` tried to create a SQLite connection, preventing persistent configuration from loading and causing cascading `KeyNotFoundException` errors.

## Root Cause
- The project had BOTH `System.Data.SQLite` 2.0.3 AND `System.Data.SQLite.Core` 1.0.119
- Version 2.0.3 looks for a native DLL named `e_sqlite3.dll` (new naming convention)
- Version 1.0.119 looks for `SQLite.Interop.dll` (legacy naming)
- The build was resolving to 2.0.3, but we only had the native binaries for 1.0.119
- Version 2.0.3 is not properly packaged for .NET Core/.NET 10 and doesn't include native binaries

## Solution Implemented
1. **Removed conflicting package**: Removed `System.Data.SQLite` version 2.0.3 from `RPS 4.csproj`

2. **Kept working packages**: Retained `System.Data.SQLite.Core` 1.0.119 and `Stub.System.Data.SQLite.Core.NetStandard` 1.0.119
   - These versions use the `SQLite.Interop.dll` naming convention
   - The stub package properly includes native binaries for .NET Standard/.NET Core

3. **Added Platform Target**: Set `<PlatformTarget>x86</PlatformTarget>` in the project properties
   - Ensures consistent architecture for all dependencies
   - Matches the win-x86 native binaries

4. **Custom Build Target**: Added `CopySQLiteNativeBinaries` MSBuild target
   - Copies `SQLite.Interop.dll` from NuGet cache to output directory after build
   - Uses `$(NuGetPackageRoot)` for reliable cross-machine compatibility
   - Provides clear success/error messages during build

## Files Modified
- `RPS 4/RPS 4.csproj`: Removed System.Data.SQLite 2.0.3, added platform target, and added build target

## Important Note
After making these changes, you may need to:
1. Close Visual Studio (to release any locked DLL files)
2. Manually delete `bin` and `obj` folders if needed
3. Reopen and rebuild

OR simply rebuild from a fresh command prompt:
```powershell
dotnet clean
dotnet build
```

## Verification
After the fix:
- ✅ Build succeeds with message: "Copied SQLite.Interop.dll to bin\Debug\net10.0-windows\"
- ✅ Both `SQLite.Interop.dll` (1.0.119) and `System.Data.SQLite.dll` (1.0.119) are in the output folder
- ✅ The application looks for `SQLite.Interop.dll`, not `e_sqlite3.dll`
- ✅ Tests continue to pass

## Additional Fix: InvalidCastException

After resolving the DLL issue, a second problem appeared: `System.InvalidCastException` when reading from the database. 

**Problem:** The code assumed all database values were strings and called `reader.GetString(1)`, but some values were NULL or of different types.

**Solution:** Updated `Config.loadPersistantConfig()` to:
1. Check for NULL values using `reader.IsDBNull()`
2. Skip rows with null/empty keys
3. Handle values of any type using `reader.GetValue()` as fallback
4. Log warnings for non-string value types

This makes the config loading more robust against database schema variations and NULL values.

## Next Steps
The application should now be able to:
1. Initialize the SQLite database connection successfully
2. Load persistent configuration from `C:\ProgramData\Random Photo Screensaver\settings.sqlite`
3. Complete the config mode startup sequence without `DllNotFoundException`
4. Properly respond to `getPersistant()` calls without `KeyNotFoundException`

## Alternative Considered
We could migrate to `Microsoft.Data.Sqlite` (version 10.0.8), which is Microsoft's modern, officially recommended SQLite provider for .NET Core and later. This would require code changes in `DBConnector.cs` to use the new API, but would provide:
- Better .NET 10+ support
- Official Microsoft backing
- More consistent cross-platform behavior
- Modern async patterns
- No native DLL version conflicts

For now, the consolidated 1.0.119 package approach maintains compatibility with existing code while fixing the runtime issue.
