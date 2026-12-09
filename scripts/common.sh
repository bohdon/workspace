#! /bin/bash

# shared utils for running setup scripts

workspace_dir=$(readlink -f "$(dirname "${BASH_SOURCE[0]}")/..")

if [[ "$OSTYPE" == "darwin"* ]]; then
    platform="mac"
    installer="brew"
    bashrc_file="$HOME/.zshrc"
elif [[ "$OSTYPE" == "cygwin" || "$OSTYPE" == "msys"* ]]; then
    platform="win"
    installer="choco"
    bashrc_file="$HOME/.bashrc"
elif [[ "$OSTYPE" == "linux-gnu"* ]]; then
    platform="linux"
    installer="sudo apt-get"
    bashrc_file="$HOME/.bashrc"
else
    echo "Unknown platform: '${OSTYPE}'"
    exit 1
fi

# colors
reset=$'\e[0m'
bold=$'\e[1m'
cyan=$'\e[36m'
grey=$'\e[90m'
blue=$'\e[94m'
white=$'\e[97m'

# shared utilities (multiselect, choice, selected, confirm, link)
. "${workspace_dir}/prefs/shell/common/utils.sh"

install_pkgs() {
    if [[ $1 ]]; then
        set -x
        $installer install -y $@
        { set +x; } 2>/dev/null
    else
        echo "${grey}No apps to install${reset}"
    fi
}

# copy a settings file out of an app's config dir and into this repo
gather() {
    if [ ! -f "$1" ]; then
        echo "No $1, skipping"
        return
    fi

    mkdir -p "$(dirname "$2")"
    cp -av "$1" "$2"
}

# run "<APP>_gather" if the platform script defines that app
gather_app() {
    if declare -f "${1}_gather" >/dev/null; then
        "${1}_gather"
    else
        echo "${grey}No gather script for '${1}' on '${platform}'${reset}"
    fi
}

gather_apps() {
    echo -e "\n${bold}Select prefs to gather${reset}"

    declare -a apps=()
    multiselect apps $ALL_APPS || return 0

    if [ ${#apps[@]} -eq 0 ]; then
        echo "${grey}No apps selected${reset}"
    else
        if confirm; then
            for app in "${apps[@]}"; do
                gather_app "$app"
            done
        else
            echo "Cancelled"
        fi
    fi
}

install_bashrc() {
    local src="${1/#$HOME\//\~/}"
    local comment="# https://github.com/bohdon/workspace"
    local line="[ -f $src ] && . $src"

    if [[ -f "$bashrc_file" ]] && grep -Fqx "$line" "$bashrc_file"; then
        echo "${grey}${bashrc_file} unchanged${reset}"
        return
    fi

    if [[ -f "$bashrc_file" ]] && grep -Fqx "$comment" "$bashrc_file"; then
        local tmp
        tmp=$(mktemp)
        awk -v c="$comment" -v line="$line" '
            $0 == c { print; getline; print line; next }
            { print }
        ' "$bashrc_file" > "$tmp"
        cat "$tmp" > "$bashrc_file" && rm -f "$tmp"
        echo "Upgraded $bashrc_file"
    else
        [[ -s "$bashrc_file" ]] && printf '\n' >> "$bashrc_file"
        printf '%s\n%s\n' "$comment" "$line" >> "$bashrc_file"
        echo "Updated $bashrc_file"
    fi
}
