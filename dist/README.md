# dist/ — distribution artifacts

The local build keeps the current expanded application here. It stores versioned ZIPs,
installers and SHA-256 checksums in `../AniVault-Backup/V<version>/`. Binaries are git-ignored.

## What each file is

| File | What it is |
|---|---|
| `AniVault-<version>-win-x64-portable.zip` | **Portable build (primary).** Extract, run `AniVault/AniVault.exe`. No install, no .NET needed. On first launch it asks where to keep your library data. |
| `AniVault-<version>-win-x64-portable/` | The current expanded build in this directory. |
| `AniVault-<version>-Setup.exe` | Optional per-user installer (Inno Setup). No admin prompt, Start-menu shortcut. Installs the same application and playback files as the ZIP. To remove it, delete the application folder and the shortcut. |
| `SHA256SUMS.txt` | Plain-text SHA-256 checksums of the `.zip` and `Setup.exe`, one per line. Lets anyone verify a download wasn't corrupted or tampered with (`Get-FileHash file.zip` and compare). Safe to ignore if you don't need it. |

## Build

```powershell
pwsh build/publish.ps1          # expanded build here and ZIP in the version archive
pwsh build/make-installer.ps1   # Setup.exe in the version archive
```

Version comes from `<Version>` in `src/AniVault/AniVault.csproj`.
Keep the LibVLCSharp DLLs and the `libvlc/` folder beside `AniVault.exe` for in-app playback.

## Release checklist

1. Bump `<Version>` in `src/AniVault/AniVault.csproj`.
2. Run both scripts above.
3. The tag-triggered `release.yml` workflow uses `-ReleaseOutput` to collect
   `dist/*.zip`, `dist/*.exe` and `dist/SHA256SUMS.txt` on the GitHub runner.
