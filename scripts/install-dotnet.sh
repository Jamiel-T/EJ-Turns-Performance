#!/usr/bin/env bash
set -euo pipefail

install_dir="${DOTNET_INSTALL_DIR:-$HOME/.dotnet}"
installer_path="$(mktemp)"
trap 'rm -f "$installer_path"' EXIT

curl --fail --silent --show-error --location \
    https://dot.net/v1/dotnet-install.sh \
    --output "$installer_path"

bash "$installer_path" --channel 10.0 --install-dir "$install_dir" --no-path

if [[ ! -x "$install_dir/dotnet" ]]; then
    echo "The .NET SDK installer did not create '$install_dir/dotnet'." >&2
    exit 1
fi

sdks=$("$install_dir/dotnet" --list-sdks)
if ! sdk="$(printf '%s\n' "$sdks" | grep -m 1 '^10\.0\.')"; then
    echo "The .NET 10 SDK was not found after installation." >&2
    exit 1
fi

printf 'Installed %s\n' "$sdk"
printf 'Add "%s" to PATH to use dotnet from a new terminal.\n' "$install_dir"
