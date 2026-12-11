#! /bin/bash

# Apply core Ptyxis terminal preferences from prefs/Ptyxis/settings.ini

set -euo pipefail

script_dir="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
settings_file="${1:-$script_dir/settings.ini}"

if ! command -v gsettings >/dev/null 2>&1; then
    echo "gsettings not found, cannot apply Ptyxis prefs" >&2
    exit 1
fi

if ! gsettings list-keys org.gnome.Ptyxis >/dev/null 2>&1; then
    echo "Ptyxis gsettings schema not found, skipping" >&2
    exit 1
fi

if [[ ! -f "$settings_file" ]]; then
    echo "Ptyxis settings file not found: $settings_file" >&2
    exit 1
fi

ensure_default_profile_uuid() {
    local uuid
    uuid="$(gsettings get org.gnome.Ptyxis default-profile-uuid | tr -d "'")"
    if [[ -z "$uuid" ]]; then
        uuid="$(gsettings get org.gnome.Ptyxis profile-uuids | grep -oE "[0-9a-fA-F-]{8,}" | head -n 1 || true)"
        if [[ -z "$uuid" ]]; then
            if command -v uuidgen >/dev/null 2>&1; then
                uuid="$(uuidgen | tr -d '-' | tr '[:upper:]' '[:lower:]')"
            else
                uuid="$(tr -d '-' < /proc/sys/kernel/random/uuid)"
            fi
            gsettings set org.gnome.Ptyxis profile-uuids "['${uuid}']"
        fi
        gsettings set org.gnome.Ptyxis default-profile-uuid "'${uuid}'"
    fi
    printf '%s' "$uuid"
}

section=""
profile_schema=""
updated=0

while IFS= read -r line || [[ -n "$line" ]]; do
    # strip trailing CR if present
    line="${line%$'\r'}"
    # skip blank lines and comments
    [[ -z "$line" || "$line" == \#* ]] && continue

    if [[ "$line" =~ ^\[(.+)\]$ ]]; then
        section="${BASH_REMATCH[1]}"
        if [[ "$section" == "org.gnome.Ptyxis.Profile" && -z "$profile_schema" ]]; then
            profile_uuid="$(ensure_default_profile_uuid)"
            profile_schema="org.gnome.Ptyxis.Profile:/org/gnome/Ptyxis/Profiles/${profile_uuid}/"
        fi
        continue
    fi

    if [[ "$line" != *=* ]]; then
        continue
    fi

    key="${line%%=*}"
    val="${line#*=}"

    case "$section" in
        org.gnome.Ptyxis)
            target_schema="org.gnome.Ptyxis"
            ;;
        org.gnome.Ptyxis.Profile)
            target_schema="$profile_schema"
            ;;
        org.gnome.Ptyxis.Shortcuts)
            target_schema="org.gnome.Ptyxis.Shortcuts"
            ;;
        *)
            echo "Unknown section '[$section]', skipping $key" >&2
            continue
            ;;
    esac

    current="$(gsettings get "$target_schema" "$key")"
    if [[ "$current" != "$val" ]]; then
        gsettings set "$target_schema" "$key" "$val"
        echo "  $key = $val"
        updated=$((updated + 1))
    fi
done < "$settings_file"

if [[ "$updated" -eq 0 ]]; then
    echo "Ptyxis prefs already up to date"
else
    echo "Updated $updated Ptyxis setting(s)"
fi
