#! /bin/bash

# shared shell menu/prompt utilities

# show a multi select menu
# usage: multiselect RESULT_ARRAY "A" "B" ...
multiselect() {
    local -n _out=$1; shift
    local opts=("$@") n=$# total=$(( $# + 1 )) cur=0 i key box ptr label_style all_sel
    local reset=$'\e[0m' ul=$'\e[4m' grey=$'\e[90m' blue=$'\e[94m' white=$'\e[97m'
    local menu_lines=$(( n + 2 ))

    # selection state
    local -a sel=()
    for ((i=0; i<n; i++)); do sel[i]=0; done

    # hide cursor, show it on return
    tput civis; trap 'tput cnorm' RETURN

    # help text directly under the prompt, followed by a blank line
    printf ' %s[↑/↓] navigate • [space] select • [enter] confirm • [esc] cancel%s\n\n' "$grey" "$reset"

    while true; do
        # check if all options are currently selected
        all_sel=1
        for ((i=0; i<n; i++)); do
            if [[ ${sel[i]} == 0 ]]; then all_sel=0; break; fi
        done

        # row 0: Select All
        ptr=" "; label_style="$white"
        if [[ $cur == 0 ]]; then ptr="❯"; label_style="${white}${ul}"; fi
        box="${grey}○${reset}"
        if [[ $all_sel == 1 && $n -gt 0 ]]; then box="${blue}●${reset}"; fi
        printf '\r\033[K %s%s%s %s %sSelect All%s\n' "$white" "$ptr" "$reset" "$box" "$label_style" "$reset"

        # divider line
        printf '\r\033[K   %s────────────────────%s\n' "$grey" "$reset"

        # option rows (1..n map to opts[0..n-1])
        for ((i=0; i<n; i++)); do
            ptr=" "; label_style="$white"
            if [[ $((i + 1)) == "$cur" ]]; then ptr="❯"; label_style="${white}${ul}"; fi
            box="${grey}○${reset}"
            if [[ ${sel[i]} == 1 ]]; then box="${blue}●${reset}"; fi
            printf '\r\033[K %s%s%s %s %s%s%s\n' "$white" "$ptr" "$reset" "$box" "$label_style" "${opts[i]}" "$reset"
        done

        # one raw keypress without echo; Enter reads as an empty string
        IFS= read -rsn1 key
        # arrow keys send ESC plus 2 more bytes: "[A" for up, "[B" for down
        if [[ $key == $'\e' ]]; then read -rsn2 -t 0.01 key || key=esc; fi
        case $key in
            # up or k: previous row, wrapping around
            '[A'|k) cur=$(( (cur - 1 + total) % total ));;
            # down or j: next row, wrapping around
            '[B'|j) cur=$(( (cur + 1) % total ));;
            # space toggles Select All (row 0) or the focused option
            ' ')
                if [[ $cur == 0 ]]; then
                    local next=$(( 1 - all_sel ))
                    for ((i=0; i<n; i++)); do sel[i]=$next; done
                else
                    sel[$((cur - 1))]=$(( 1 - sel[$((cur - 1))] ))
                fi
                ;;
            # Enter confirms: erase help + blank line + menu and park cursor under the prompt
            '') printf '\033[%dA\r\033[J' "$((menu_lines + 2))"; break;;
            # Esc cancels: erase menu, clear output, and return non-zero
            esc)
                printf '\033[%dA\r\033[J' "$((menu_lines + 2))"
                _out=()
                printf '  %s\n\n' "${grey}cancelled${reset}"
                return 1
                ;;
        esac
        # move back up menu_lines so the next redraw overwrites the menu in place
        printf '\033[%dA' "$menu_lines"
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
            printf '  %s•%s %s%s%s\n' "$blue" "$reset" "$white" "$label" "$reset"
        done
    fi
    printf '\n'
}

# show a single-select choice menu
# usage: choice [options] RESULT_VAR "A" "B" ...
# options:
#   -d, --default VALUE     pre-select the option matching VALUE
#   -p, --prefix ARRAY      parallel array of per-option prefixes (e.g. icons/swatches)
#   -v, --preview FUNC      callback `FUNC index value` to render a live preview line above the menu
choice() {
    local _default="" _prefix_arr="" _preview=""
    while [[ $1 == -* ]]; do
        case $1 in
            -d|--default) _default="$2"; shift 2;;
            -p|--prefix)  _prefix_arr="$2"; shift 2;;
            -v|--preview) _preview="$2"; shift 2;;
            --)           shift; break;;
            *)            echo "choice: unknown option '$1'" >&2; return 1;;
        esac
    done

    local -n _out=$1; shift
    local opts=("$@") n=$# cur=0 i key box ptr label_style prefix=""
    if [[ -n "$_prefix_arr" ]]; then
        local -n _prefixes="$_prefix_arr"
    fi
    if [[ -n "$_default" ]]; then
        for ((i=0; i<n; i++)); do
            if [[ "${opts[i]}" == "$_default" ]]; then cur=$i; break; fi
        done
    fi

    local reset=$'\e[0m' ul=$'\e[4m' grey=$'\e[90m' blue=$'\e[94m' white=$'\e[97m'
    local loop_lines=$n
    [[ -n "$_preview" ]] && loop_lines=$(( n + 2 ))

    # hide cursor, show it on return
    tput civis; trap 'tput cnorm' RETURN

    # help text directly under the prompt, followed by a blank line
    printf ' %s[↑/↓] navigate • [enter] confirm • [esc] cancel%s\n\n' "$grey" "$reset"

    while true; do
        if [[ -n "$_preview" ]]; then
            printf '\r\033[K'
            "$_preview" "$cur" "${opts[cur]}"
            printf '\n\n'
        fi

        for ((i=0; i<n; i++)); do
            ptr=" "; label_style="$white"; box="${grey}○${reset}"
            if [[ $i == "$cur" ]]; then
                ptr="❯"; label_style="${white}${ul}"; box="${blue}●${reset}"
            fi
            prefix=""
            [[ -n "$_prefix_arr" ]] && prefix="${_prefixes[i]}"
            printf '\r\033[K %s%s%s %s %s%s%s%s\n' "$white" "$ptr" "$reset" "$box" "$prefix" "$label_style" "${opts[i]}" "$reset"
        done

        # one raw keypress without echo; Enter reads as an empty string
        IFS= read -rsn1 key
        # arrow keys send ESC plus 2 more bytes: "[A" for up, "[B" for down
        if [[ $key == $'\e' ]]; then read -rsn2 -t 0.01 key || key=esc; fi
        case $key in
            # up or k: previous row, wrapping around
            '[A'|k) cur=$(( (cur - 1 + n) % n ));;
            # down or j: next row, wrapping around
            '[B'|j) cur=$(( (cur + 1) % n ));;
            # Enter confirms: erase help + blank line + menu and park cursor under the prompt
            '')     printf '\033[%dA\r\033[J' "$((loop_lines + 2))"; break;;
            # Esc cancels: erase menu, clear output, and return non-zero
            esc)
                printf '\033[%dA\r\033[J' "$((loop_lines + 2))"
                _out=""
                printf '  %s\n\n' "${grey}cancelled${reset}"
                return 1
                ;;
        esac
        # move back up loop_lines so the next redraw overwrites the menu in place
        printf '\033[%dA' "$loop_lines"
    done

    _out="${opts[cur]}"
    prefix=""
    [[ -n "$_prefix_arr" ]] && prefix="${_prefixes[cur]}"
    printf '  %s•%s %s%s%s%s\n\n' "$blue" "$reset" "$prefix" "$white" "$_out" "$reset"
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

# Show a confirmation prompt before changes
confirm() {
    local bold=$'\e[1m' reset=$'\e[0m'
    local answer
    echo -e "${bold}Apply the selected changes?${reset}"
    choice answer "Yes" "No"
    [[ "$answer" == "Yes" ]]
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
