$ErrorActionPreference = "Stop"

$InfoFile = "INFO"
$PayloadDir = "payload"

# 1. Read package name and version from INFO
if (-not (Test-Path $InfoFile)) {
    Write-Error "Error: '$InfoFile' not found."
}

$InfoContent = Get-Content $InfoFile
$PkgName = ($InfoContent | Select-String '^package=' | Select-Object -First 1) -replace '^package="?([^"\r\n]+)"?.*', '$1'
$PkgVer  = ($InfoContent | Select-String '^version=' | Select-Object -First 1) -replace '^version="?([^"\r\n]+)"?.*', '$1'

if ([string]::IsNullOrWhiteSpace($PkgName) -or [string]::IsNullOrWhiteSpace($PkgVer)) {
    Write-Error "Error: Could not read 'package' or 'version' from '$InfoFile'."
}

$SpkFile = "$PkgName-$PkgVer.spk"

# 2. Verify payload directory and check for at least one .dll file
if (-not (Test-Path $PayloadDir)) {
    Write-Error "Error: '$PayloadDir\' directory not found."
}

$Dlls = Get-ChildItem -Path $PayloadDir -Filter "*.dll" -File
if ($Dlls.Count -eq 0) {
    Write-Error "Error: No .dll files found in '$PayloadDir\'."
}

Write-Host "Building $SpkFile with $($Dlls.Count) DLL(s):" -ForegroundColor Cyan
$Dlls | ForEach-Object { Write-Host "  - $($_.Name)" }

# 3. Convert INFO, scripts/*, and WIZARD_UIFILES/*.sh to Unix LF line endings (UTF-8 without BOM)
$Utf8NoBom = New-Object System.Text.UTF8Encoding $false
$TextFiles = @((Get-Item $InfoFile)) +
             (Get-ChildItem -Path "scripts" -File) +
             (Get-ChildItem -Path "WIZARD_UIFILES" -Filter "*.sh" -File)

foreach ($File in $TextFiles) {
    $Normalized = ([System.IO.File]::ReadAllText($File.FullName)) -replace "`r`n", "`n"
    [System.IO.File]::WriteAllText($File.FullName, $Normalized, $Utf8NoBom)
}

# 4. Pack package.tgz and .spk with proper POSIX 0755 permissions on scripts & wizards
Remove-Item -Force -ErrorAction SilentlyContinue "package.tgz", $SpkFile

$PyScript = @"
import os, tarfile

with tarfile.open("package.tgz", "w:gz") as tgz:
    for fn in sorted(os.listdir("$PayloadDir")):
        full = os.path.join("$PayloadDir", fn)
        if os.path.isfile(full):
            ti = tgz.gettarinfo(full, arcname=fn)
            ti.mode = 0o644
            with open(full, "rb") as f:
                tgz.addfile(ti, f)

items = ["INFO", "package.tgz", "conf", "scripts", "WIZARD_UIFILES", "PACKAGE_ICON.PNG", "PACKAGE_ICON_256.PNG"]

with tarfile.open("$SpkFile", "w") as spk:
    for item in items:
        if not os.path.exists(item):
            continue
        if os.path.isfile(item):
            ti = spk.gettarinfo(item, arcname=item)
            ti.mode = 0o644
            with open(item, "rb") as f:
                spk.addfile(ti, f)
        else:
            for root, _, files in os.walk(item):
                for fn in sorted(files):
                    full = os.path.join(root, fn)
                    arc = full.replace("\\", "/")
                    ti = spk.gettarinfo(full, arcname=arc)
                    ti.mode = 0o755 if (arc.startswith("scripts/") or arc.endswith(".sh")) else 0o644
                    with open(full, "rb") as f:
                        spk.addfile(ti, f)
"@

$PyScript | python -
if ($LASTEXITCODE -ne 0) {
    Write-Error "Failed to pack $SpkFile via Python."
}

Write-Host "Built $SpkFile successfully." -ForegroundColor Green
