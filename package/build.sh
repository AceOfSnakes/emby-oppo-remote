#!/usr/bin/env bash
set -euo pipefail

INFO_FILE="INFO"
PAYLOAD_DIR="payload"
CLI_VER=""

# Parse optional version argument: ./build.sh 1.0.2-0005 or ./build.sh -v 1.0.2-0005
while [[ $# -gt 0 ]]; do
    case "$1" in
        -v|--version)
            CLI_VER="${2:-}"
            shift 2
            ;;
        -*)
            echo "Unknown option: $1" >&2
            exit 1
            ;;
        *)
            CLI_VER="$1"
            shift
            ;;
    esac
done

# 1. Read package name and version from INFO
if [ ! -f "$INFO_FILE" ]; then
    echo "Error: '$INFO_FILE' not found." >&2
    exit 1
fi

PKG_NAME=$(awk -F'=' '/^package=/ {gsub(/["\r]/, "", $2); print $2; exit}' "$INFO_FILE")

if [ -n "$CLI_VER" ]; then
    PKG_VER="$CLI_VER"
else
    PKG_VER=$(awk -F'=' '/^version=/ {gsub(/["\r]/, "", $2); print $2; exit}' "$INFO_FILE")
fi

if [ -z "$PKG_NAME" ] || [ -z "$PKG_VER" ]; then
    echo "Error: Could not read 'package' or 'version' from '$INFO_FILE'." >&2
    exit 1
fi

SPK_FILE="${PKG_NAME}-${PKG_VER}.spk"

# 2. Gather Release DLLs into payload/
mkdir -p "$PAYLOAD_DIR"
rm -f "$PAYLOAD_DIR"/*.dll
find .. -path "*/bin/Release/*" -type f -name "Emby*.dll" -exec cp -t "./$PAYLOAD_DIR" {} +

shopt -s nullglob
DLLS=("$PAYLOAD_DIR"/*.dll)
shopt -u nullglob

if [ ${#DLLS[@]} -eq 0 ]; then
    echo "Error: No .dll files found in '$PAYLOAD_DIR/'." >&2
    exit 1
fi

echo "Building ${SPK_FILE} with ${#DLLS[@]} DLL(s):"
printf '  - %s\n' "${DLLS[@]}"

# 3. Stage INFO with injected version (leaving git-tracked INFO untouched)
TMP_DIR=$(mktemp -d)
trap 'rm -rf "$TMP_DIR"' EXIT

sed -e 's/\r$//' -e "s/^version=.*/version=\"${PKG_VER}\"/" "$INFO_FILE" > "$TMP_DIR/INFO"

# Ensure Unix LF line endings and executable permissions on scripts/wizards
sed -i 's/\r$//' scripts/* WIZARD_UIFILES/*.sh
chmod 755 scripts/* WIZARD_UIFILES/*.sh

# 4. Pack payload into package.tgz
rm -f package.tgz "$SPK_FILE"
tar -czf package.tgz -C "$PAYLOAD_DIR" .

# 5. Pack final .spk archive using staged INFO
tar -cf "$SPK_FILE" \
    -C "$TMP_DIR" INFO \
    -C "$PWD" package.tgz conf scripts WIZARD_UIFILES PACKAGE_ICON.PNG PACKAGE_ICON_256.PNG

echo "Built $SPK_FILE successfully."
