# build/ — packaging scripts

| Script | Purpose |
|---|---|
| `make-icon.ps1` | Regenerates the ICO and 256 px PNG in `src/AniVault/Resources/Icons/`. Both are committed. Rerun when the icon design changes. |
| `publish.ps1` | Builds the self-contained **win-x64** app. Updates the expanded copy in `dist/` and archives a clean ZIP by version. |
| `make-installer.ps1` | Compiles `installer/AniVault.iss` with Inno Setup 6 and archives Setup.exe by version. Installs Inno Setup via `winget` if it is not present. Run `publish.ps1` first. |
| `archive-dist.ps1` | Organizes existing local ZIPs, installers and older expanded builds by version. Runs during local publishing and can also run on its own. |
| `installer/AniVault.iss` | Inno Setup script. Per-user install (no admin prompt), Start-menu shortcut, optional desktop icon. Installs exactly what the ZIP contains (`AniVault.exe` + `README.txt`) — deliberately **no uninstaller** and no "Installed apps" entry; removing the app is deleting the folder. Never touches the user's chosen data folder. |

## Requirements

- .NET 10 SDK
- Windows (WPF + single-file publish are Windows-only)
- Inno Setup 6 — only for `make-installer.ps1`; auto-installed via winget if missing

## Typical flow

```powershell
# from the repo root
pwsh build/publish.ps1
pwsh build/make-installer.ps1
```

Local ZIPs, installers and their SHA-256 checksums go to `../AniVault-Backup/V<version>/`,
for example `../AniVault-Backup/V2.11.4/`. Only the current expanded build stays in
`dist/`. Older expanded builds move as whole folders, with their data intact. A portable
configuration pointing into a moved folder is updated and its previous value is saved beside
it. A running copy or an external configuration that depends on the old path keeps that folder
in place. An earlier package with the same version and a different checksum goes into that
version's `PreviousBuilds/`.

The GitHub release workflow passes `-ReleaseOutput` to both scripts to collect its packages and
checksums from `dist/`.

## Notes

- `PublishTrimmed` is **off**: trimming is unsupported for WPF.
- The build is `--self-contained`, so the target machine needs no .NET install; this is
  why `AniVault.exe` is ~65 MB.
- Version comes from `<Version>` in `src/AniVault/AniVault.csproj` — bump it there.
- The portable pointer file `anivault.config.json` sits next to the exe when that folder is
  writable, otherwise the app falls back to `%LOCALAPPDATA%\AniVault\bootstrap.json`
  (e.g. when installed under Program Files).
