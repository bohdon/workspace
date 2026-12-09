#! /bin/bash

# shared shell menu/prompt utilities

# show a multi select menu
# usage: multiselect RESULT_ARRAY "A" "B" ...
multiselect() {
    local -n _out=$1; shift
    local opts=("$@") n=$# cur=0 i key box ptr color
    local reset=$'\e[0m' grey=$'\e[90m' blue=$'\e[94m' white=$'\e[97m'

    # selection state
    local -a sel=()
    for ((i=0; i<n; i++)); do sel[i]=0; done

    # hide cursor, show it on return
    tput civis; trap 'tput cnorm' RETURN

    while true; do
        # redraw all rows, \r returns to column 1 and \033[K clears the rest of each line
        for ((i=0; i<n; i++)); do
            box="◻"; ptr=" "; color="$grey"
            # the arrow marks the row the keys act on, drawn in white
            if [[ $i == "$cur" ]]; then ptr=" "; color="$white"; fi
            # filled box marks a selected option
            if [[ ${sel[i]} == 1 ]]; then box="${blue}◼${color}"; fi
            printf '\r\033[K%s %s %s %s%s\n' "$color" "$ptr" "$box" "${opts[i]}" "$reset"
        done
        printf "${grey}↑/↓ ${white}navigate ${grey}• Space: ${white}select ${grey}• Enter: ${white}confirm${reset}\n"
        # one raw keypress without echo; Enter reads as an empty string
        IFS= read -rsn1 key
        # arrow keys send ESC plus 2 more bytes: "[A" for up, "[B" for down
        if [[ $key == $'\e' ]]; then read -rsn2 -t 0.01 key || key=esc; fi
        case $key in
            # up or k: previous row, wrapping around
            '[A'|k) cur=$(( (cur - 1 + n) % n ));;
            # down or j: next row, wrapping around
            '[B'|j) cur=$(( (cur + 1) % n ));;
            # space toggles selection
            ' ')    sel[cur]=$(( 1 - sel[cur] ));;
            # Enter confirms: erase the menu (up n+1 lines, clear to end of screen) and park the cursor at its top line
            '')     printf '\033[%dA\r\033[J' "$((n + 1))"; break;;
        esac
        # move back up n+1 lines (n rows + the help lines) so the next redraw overwrites the menu in place
        printf '\033[%dA' "$((n + 1))"
    done

    _out=()
    for ((i=0; i<n; i++)); do
        # hand the chosen labels back to the caller
        if [[ ${sel[i]} == 1 ]]; then _out+=("${opts[i]}"); fi
    done

    # print the results
    local label
    if [[ ${#_out[@]} -eq 0 ]]; then
        printf '  %s\n' "${grey}none${reset}"
    else
        for label in "${_out[@]}"; do
            printf '  %s\n' "${blue}${label}${reset}"
        done
    fi
    printf '\n'
}

# Return true if an item is in an array.
# usage: selected ARRAY_NAME ITEM
selected() {
    local -n arr=$1
    local item
    for item in "${arr[@]}"; do
        [[ "$item" == "$2" ]] && return 0
    done
    return 1
}

# Show a y/n confirmation before changes
confirm() {
    local bold=$'\e[1m' grey=$'\e[90m' reset=$'\e[0m'
    local answer
    echo -e "\n${bold}Apply the selected changes? ${grey}(y/n)${reset}"
    read -r -n 1 answer
    echo
    [[ $answer =~ ^[Yy]$ ]]
}

# simple cross-platform symlink util
link() {
    local cyan=$'\e[36m' reset=$'\e[0m'
    echo -e "linking ${cyan}${2}${reset} -> ${1}"
    # use mklink if on windows
    if [[ -n "$WINDIR" ]]; then
        # determine if the link is a directory
        # also convert '/' to '\'
        if [[ -d "$1" ]]; then
            cmd <<<"mklink /D \"$(cygpath -w "$2")\" \"$(cygpath -w "$1")\"" >/dev/null
            # " # syntax highlight fix
        else
            cmd <<<"mklink \"$(cygpath -w "$2")\" \"$(cygpath -w "$1")\"" >/dev/null
            # " # syntax highlight fix
        fi
    else
        ln -sf "$1" "$2"
    fi
}
