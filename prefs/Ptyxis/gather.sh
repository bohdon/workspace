#! /bin/bash

# Gather core Ptyxis terminal preferences into prefs/Ptyxis/settings.ini

set -euo pipefail

script_dir="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
output_file="${1:-$script_dir/settings.ini}"

if ! command -v gsettings >/dev/null 2>&1; then
    echo "gsettings not found, skipping Ptyxis gather" >&2
    exit 1
fi

if ! gsettings list-keys org.gnome.Ptyxis >/dev/null 2>&1; then
    echo "Ptyxis gsettings schema not found, skipping" >&2
    exit 1
fi

app_keys=(
    interface-style
    use-system-font
    font-name
    cursor-shape
    cursor-blink-mode
    audible-bell
    visual-bell
    scrollbar-policy
)

profile_keys=(
    palette
    opacity
    bold-is-bright
    cell-height-scale
    cell-width-scale
    limit-scrollback
    scrollback-lines
)

get_default_profile_uuid() {
    local uuid
    uuid="$(gsettings get org.gnome.Ptyxis default-profile-uuid | tr -d "'")"
    if [[ -z "$uuid" ]]; then
        uuid="$(gsettings get org.gnome.Ptyxis profile-uuids | grep -oE "[0-9a-fA-F-]{8,}" | head -n 1 || true)"
    fi
    printf '%s' "$uuid"
}

mkdir -p "$(dirname "$output_file")"

{
    echo "# Core Ptyxis preferences (gathered via prefs/Ptyxis/gather.sh)"
    echo ""
    echo "[org.gnome.Ptyxis]"
    for key in "${app_keys[@]}"; do
        val="$(gsettings get org.gnome.Ptyxis "$key")"
        echo "${key}=${val}"
    done

    profile_uuid="$(get_default_profile_uuid)"
    if [[ -n "$profile_uuid" ]]; then
        profile_schema="org.gnome.Ptyxis.Profile:/org/gnome/Ptyxis/Profiles/${profile_uuid}/"
        echo ""
        echo "[org.gnome.Ptyxis.Profile]"
        for key in "${profile_keys[@]}"; do
            val="$(gsettings get "$profile_schema" "$key")"
            echo "${key}=${val}"
        done
    else
        echo "Warning: no default Ptyxis profile UUID found; skipped profile settings" >&2
    fi
} > "$output_file"

echo "Gathered Ptyxis prefs -> $output_file"
