#!/usr/bin/env bash
set -euo pipefail

INFO_FILE="INFO"
PAYLOAD_DIR="payload"

# 1. Read package name and version from INFO
if [ ! -f "$INFO_FILE" ]; then
    echo "Error: '$INFO_FILE' not found." >&2
    exit 1
fi

PKG_NAME=$(awk -F'=' '/^package=/ {gsub(/["\r]/, "", $2); print $2; exit}' "$INFO_FILE")
PKG_VER=$(awk -F'=' '/^version=/ {gsub(/["\r]/, "", $2); print $2; exit}' "$INFO_FILE")

if [ -z "$PKG_NAME" ] || [ -z "$PKG_VER" ]; then
    echo "Error: Could not read 'package' or 'version' from '$INFO_FILE'." >&2
    exit 1
fi

SPK_FILE="${PKG_NAME}-${PKG_VER}.spk"

# 2. Verify payload directory and check for at least one .dll file
if [ ! -d "$PAYLOAD_DIR" ]; then
    echo "Error: '$PAYLOAD_DIR/' directory not found." >&2
    exit 1
fi

shopt -s nullglob
DLLS=("$PAYLOAD_DIR"/*.dll)
shopt -u nullglob

if [ ${#DLLS[@]} -eq 0 ]; then
    echo "Error: No .dll files found in '$PAYLOAD_DIR/'." >&2
    exit 1
fi

echo "Building ${SPK_FILE} with ${#DLLS[@]} DLL(s):"
printf '  - %s\n' "${DLLS[@]}"

# 3. Ensure Unix LF line endings and executable permissions on scripts/wizards
sed -i 's/\r$//' "$INFO_FILE" scripts/* WIZARD_UIFILES/*.sh
chmod 755 scripts/* WIZARD_UIFILES/*.sh

# 4. Pack payload into package.tgz
rm -f package.tgz "$SPK_FILE"
tar -czf package.tgz -C "$PAYLOAD_DIR" .

# 5. Pack final .spk archive
tar -cf "$SPK_FILE" \
    "$INFO_FILE" \
    package.tgz \
    conf \
    scripts \
    WIZARD_UIFILES \
    PACKAGE_ICON.PNG \
    PACKAGE_ICON_256.PNG

echo "Built $SPK_FILE successfully."
