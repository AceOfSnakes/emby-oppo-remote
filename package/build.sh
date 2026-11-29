#!/usr/bin/env bash
set -euo pipefail

PAYLOAD_DIR="payload"
PKG_NAME="EmbyOppoIntegration"
PKG_VER="1.0.0-0001"
SPK_FILE="${PKG_NAME}-${PKG_VER}.spk"

# 1. Verify payload directory and check for at least one .dll file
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

echo "Found ${#DLLS[@]} DLL(s) in '$PAYLOAD_DIR/':"
printf '  - %s\n' "${DLLS[@]}"

# 2. Ensure Unix LF line endings and executable permissions on scripts/wizards
sed -i 's/\r$//' scripts/* WIZARD_UIFILES/*.sh
chmod 755 scripts/* WIZARD_UIFILES/*.sh

# 3. Pack payload into package.tgz
rm -f package.tgz "$SPK_FILE"
tar -czf package.tgz -C "$PAYLOAD_DIR" .

# 4. Pack final .spk archive
tar -cf "$SPK_FILE" \
    INFO \
    package.tgz \
    conf \
    scripts \
    WIZARD_UIFILES \
    PACKAGE_ICON.PNG \
    PACKAGE_ICON_256.PNG

echo "Built $SPK_FILE successfully."
