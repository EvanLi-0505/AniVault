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

Local ZIPs and installers go to `../AniVault-Backup/V<version>/`,
for example `../AniVault-Backup/V2.11.4/`. Only the current expanded build stays in
`dist/`. Older expanded builds move as whole folders, with their data intact. A portable
configuration pointing into a moved folder is updated and its previous value is saved beside
it. A running copy or an external configuration that depends on the old path keeps that folder
in place. An earlier package with the same version and a different checksum goes into that
version's `PreviousBuilds/`.

The GitHub release workflow passes `-ReleaseOutput` to both scripts to collect its packages and
checksums from `dist/`.

## Local installer smoke test

Use `/ANIVAULTQA=1` with an installer built from the current script. This installs the same
payload in a new folder directly under `%TEMP%` and skips Start menu and desktop shortcuts,
legacy upgrade cleanup, and automatic launch. Use an isolated Windows environment for
testing older installers that do not support this switch or for testing actual shortcut
creation and upgrades.

```powershell
$setup = Resolve-Path -LiteralPath (Read-Host 'Path to Setup.exe freshly compiled from this checkout')
$qaDir = Join-Path $env:TEMP "anivault-setup-qa-$([guid]::NewGuid().ToString('N'))"
$process = Start-Process -FilePath $setup.Path -ArgumentList @(
    '/ANIVAULTQA=1', '/VERYSILENT', '/SUPPRESSMSGBOXES', '/SP-', '/NORESTART',
    "/DIR=`"$qaDir`"", "/LOG=`"$qaDir.log`""
) -Wait -PassThru -WindowStyle Hidden
if ($process.ExitCode -ne 0) { throw "Setup failed. See $qaDir.log" }
Get-Item -LiteralPath (Join-Path $qaDir 'AniVault.exe')
```

After verifying the files, remove the temporary installation folder.

## Notes

- `PublishTrimmed` is **off**: trimming is unsupported for WPF.
- The build is `--self-contained`, so the target machine needs no .NET install; this is
  why `AniVault.exe` is ~65 MB.
- Version comes from `<Version>` in `src/AniVault/AniVault.csproj` — bump it there.
- The portable pointer file `anivault.config.json` sits next to the exe when that folder is
  writable, otherwise the app falls back to `%LOCALAPPDATA%\AniVault\bootstrap.json`
  (e.g. when installed under Program Files).
