# VS Code + GitHub quick guide (Windows / Android)

## First-time setup checklist

- [ ] Install .NET 10 SDK compatible with the project's MAUI workload.
- [ ] Install the VS Code `.NET MAUI` extension.
- [ ] Sign into C# Dev Kit if prompted.
- [ ] Install the `maui` workload and verify with `dotnet workload list`.
- [ ] Install Android SDK, platform tools, a compatible JDK, and an emulator.
- [ ] Open the folder containing `WaveEye.csproj` in VS Code.
- [ ] Run `dotnet restore .\WaveEye.csproj`.
- [ ] Run `dotnet build .\WaveEye.csproj -f net10.0-android`.
- [ ] Pick an Android device from the MAUI device picker and press F5.

## Common problems

### `dotnet` is not recognized
Install the .NET SDK, restart VS Code, and open a new integrated terminal. Check `dotnet --info`.

### `NETSDK1147` or missing MAUI workload
Run `dotnet workload list`. Install/repair the MAUI workload from Visual Studio Installer or `dotnet workload install maui`, then restore again.

### Android SDK/JDK not found
Use the .NET MAUI extension setup walkthrough or configure the Android SDK/JDK paths in the local environment. Don't commit machine-specific paths to the repository.

### Build succeeds but F5 has no device
Start an emulator, then run **.NET MAUI: Pick Android Device** from the Command Palette.

### Stale image/resource error
Stop debugging, close VS Code, delete `bin` and `obj`, reopen the project folder, run restore, and build again. Check that the resource path and filename in the `.csproj` exactly match the actual file.

## Git hygiene

Commit source files and app assets; do not commit `bin`, `obj`, generated APK/AAB files, signing keys, tokens, or private environment settings. Use branch names such as `main`, `feature/trend-chart`, and `fix/android-build`.
