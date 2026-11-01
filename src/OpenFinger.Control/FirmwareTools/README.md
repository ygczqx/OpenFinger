Release packaging notes for firmware flashing:

- Preferred release layout:
  - `OpenFinger.Control.exe`
  - `openfinger_firmware_tool.exe`
  - `FirmwarePackages\...`
  - `FirmwareTools\espflash.exe`

- `openfinger_firmware_tool.exe` resolves flashing backends in this order:
  1. Bundled `FirmwareTools\espflash.exe`
  2. Bundled `FirmwareTools\espflash\espflash.exe`
  3. Adjacent `espflash.exe`
  4. Repository-local development binary under `.codex_temp\cargo-root\bin\espflash.exe`
  5. Cargo user binary under `%USERPROFILE%\.cargo\bin\espflash.exe`
  6. Global PATH fallback

- Release builds should ship a standalone `espflash.exe` here.
- Do not depend on Python in end-user releases.

Development setup (the checked-in tree has no `espflash.exe`; `*.exe` is gitignored):

```powershell
$version = '4.4.0'
$asset = 'espflash-x86_64-pc-windows-msvc.zip'
$url = "https://github.com/esp-rs/espflash/releases/download/v$version/$asset"
$work = Join-Path $env:TEMP "espflash-$version"
New-Item -ItemType Directory -Force -Path $work | Out-Null
Invoke-WebRequest -Uri $url -OutFile (Join-Path $work $asset)
Expand-Archive -LiteralPath (Join-Path $work $asset) -DestinationPath (Join-Path $work 'extract') -Force
Copy-Item (Get-ChildItem (Join-Path $work 'extract') -Filter espflash.exe -Recurse |
    Select-Object -First 1).FullName -Destination . -Force
```

- Write it to `src\OpenFinger.Control\FirmwareTools\espflash.exe`. The project file copies `FirmwareTools\**\*` into the GUI output, so both the repository-local candidate and the bundled candidate resolve after any GUI build.
- `v4.4.0` is the version `.github/workflows/ci.yml` and `release.yml` download. Keep them in sync when bumping.
