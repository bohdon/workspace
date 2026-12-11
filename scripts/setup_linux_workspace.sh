#! /bin/bash

collect_workspace() {
    echo "Select workspace features"
    declare -ga chosen_ws=()
    multiselect chosen_ws "bashrc" "Ptyxis prefs" "Keybindings" "Mouse prefs" "Caps Lock as Control" "VS Code prefs" "Zed prefs" "gitconfig"
}

apply_workspace() {
    echo -e "\nApplying workspace..."

    if selected chosen_ws "bashrc"; then
        install_bashrc "${workspace_dir}/prefs/shell/${platform}/bashrc"
    fi

    if selected chosen_ws "Ptyxis prefs"; then
        bash "${workspace_dir}/prefs/Ptyxis/install.sh"
    fi

    if selected chosen_ws "Keybindings"; then
        echo "Setting keybindings..."

        # switch app windows with alt+`
        gsettings set org.gnome.desktop.wm.keybindings switch-group "['<Alt>grave']"

        # custom keybindings
        gsettings set org.gnome.settings-daemon.plugins.media-keys custom-keybindings "['/org/gnome/settings-daemon/plugins/media-keys/custom-keybindings/custom0/', '/org/gnome/settings-daemon/plugins/media-keys/custom-keybindings/custom1/']"
        # super+e to show files
        gsettings set org.gnome.settings-daemon.plugins.media-keys.custom-keybinding:/org/gnome/settings-daemon/plugins/media-keys/custom-keybindings/custom0/ name "Files"
        gsettings set org.gnome.settings-daemon.plugins.media-keys.custom-keybinding:/org/gnome/settings-daemon/plugins/media-keys/custom-keybindings/custom0/ binding "<Super>e"
        gsettings set org.gnome.settings-daemon.plugins.media-keys.custom-keybinding:/org/gnome/settings-daemon/plugins/media-keys/custom-keybindings/custom0/ command "nautilus -w"
        # super+` to toggle terminal
        gsettings set org.gnome.settings-daemon.plugins.media-keys.custom-keybinding:/org/gnome/settings-daemon/plugins/media-keys/custom-keybindings/custom1/ name "Guake"
        gsettings set org.gnome.settings-daemon.plugins.media-keys.custom-keybinding:/org/gnome/settings-daemon/plugins/media-keys/custom-keybindings/custom1/ binding "<Super>grave"
        gsettings set org.gnome.settings-daemon.plugins.media-keys.custom-keybinding:/org/gnome/settings-daemon/plugins/media-keys/custom-keybindings/custom1/ command "guake"

        # guake keybindings
        gsettings set guake.general window-losefocus true
        gsettings set guake.keybindings.global show-hide "<Super>grave" # default F12
        gsettings set guake.general window-height 70 # default 50
        gsettings set guake.general restore-tabs-startup false # default true
        gsettings set guake.style cursor-shape 1 # default 0
        gsettings set guake.keybindings.local close-terminal "<Super>w" # default super+x
        # change just the bg and fg colors
        gsettings set guake.style.font palette '#000000000000:#cccc00000000:#4e4e9a9a0606:#c4c4a0a00000:#34346565a4a4:#757550507b7b:#060698209a9a:#d3d3d7d7cfcf:#555557575353:#efef29292929:#8a8ae2e23434:#fcfce9e94f4f:#72729f9fcfcf:#adad7f7fa8a8:#3434e2e2e2e2:#eeeeeeeeecec:#9988a692a81a:#222222222222'
        gsettings set guake.style.background transparency 100
    fi

    if selected chosen_ws "Mouse prefs"; then
        echo "Setting mouse preferences..."
        # disable mouse acceleration
        gsettings set org.gnome.desktop.peripherals.mouse accel-profile 'flat'
        # set mouse speed to default 0.0
        gsettings set org.gnome.desktop.peripherals.mouse speed 0.0
    fi

    if selected chosen_ws "Caps Lock as Control"; then
        echo "Setting Caps Lock as Control..."
        gsettings set org.gnome.desktop.input-sources xkb-options "['caps:ctrl_modifier']"
    fi

    if selected chosen_ws "VS Code prefs"; then
        cp -av "prefs/Code/win-linux/." "$HOME/.config/Code/"
    fi

    if selected chosen_ws "Zed prefs"; then
        mkdir -p "$HOME/.config/zed"
        cp -av "prefs/Zed/keymap.json" "$HOME/.config/zed/keymap.json"
        cp -av "prefs/Zed/settings.json" "$HOME/.config/zed/settings.json"
    fi

    if selected chosen_ws "gitconfig"; then
        set -x
        git config --global include.path "${workspace_dir}/prefs/git/gitconfig"
        { set +x; } 2>/dev/null
    fi
}
