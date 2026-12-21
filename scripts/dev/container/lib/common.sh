# shellcheck shell=bash
# Shared helpers for runner.sh: exit codes, messages, JSON text, hashing, random values and the output-safety scan.
# Sourced only.

# Exit codes. The verdict record always repeats the code the process exits with (README.md, "Exit codes").
readonly EXIT_PASS=0 EXIT_FAIL=1 EXIT_REFUSED=2 EXIT_ERROR=3 EXIT_SIGHUP=129 EXIT_SIGINT=130 EXIT_SIGTERM=143

# Terminal text. The terminal or the pipe reading the runner can go away during a run (a closed window, a lost session,
# a reader that exits): such a write fails with EIO or EPIPE (runner.sh handles SIGPIPE). A lost terminal line must not
# stop the run, start finalize again or change the result, so only these writes ignore their failure. Records, logs
# and the ledger are files and are not written here.
to_terminal() { # <1|2> <text>: one line to standard output (1) or standard error (2), run secrets withheld
    local t=$2
    mask_secrets t
    if [ "$1" = 2 ]; then printf '%s\n' "$t" >&2 2> /dev/null || :; else printf '%s\n' "$t" 2> /dev/null || :; fi
}

# Run secrets (the output canary and fixture passwords) this process knows. Text that can quote or name what a container
# produced is masked with them before it reaches the terminal or a record: each value becomes [withheld], the rest stays.
SECRET_VALUES=()
load_secrets() { # <secrets-file>: read the run's secret values; without a list the values already known stay
    local s
    [ -s "$1" ] || return 0
    SECRET_VALUES=()
    while IFS= read -r s || [ -n "$s" ]; do [ -z "$s" ] || SECRET_VALUES+=("$s"); done < "$1"
}
mask_secrets() { # <variable>...: withhold every known secret value in these variables, or in every element of these arrays
    local _ms_name _ms_i _ms_s
    for _ms_name in "$@"; do
        local -n _ms_v=$_ms_name
        for _ms_i in "${!_ms_v[@]}"; do
            for _ms_s in "${SECRET_VALUES[@]}"; do _ms_v[_ms_i]=${_ms_v[_ms_i]//"$_ms_s"/[withheld]}; done
        done
        unset -n _ms_v
    done
}
say()  { to_terminal 1 "[runner] $*"; }
warn() { to_terminal 2 "[runner] warning: $*"; }
utc_now()   { date -u +%Y-%m-%dT%H:%M:%SZ; }
epoch_now() { date +%s; }

# JSON text. Values are escaped here; the records are assembled with printf. Strings must be UTF-8 (paths, names).
json_escape() {
    local s=$1 out='' c i
    s=${s//\\/\\\\}; s=${s//\"/\\\"}; s=${s//$'\n'/\\n}; s=${s//$'\r'/\\r}; s=${s//$'\t'/\\t}
    if [[ $s =~ [[:cntrl:]] ]]; then
        for (( i = 0; i < ${#s}; i++ )); do
            c=${s:i:1}
            if [[ $c =~ [[:cntrl:]] ]]; then printf -v c '\\u%04x' "'$c"; fi
            out+=$c
        done
        s=$out
    fi
    printf '%s' "$s"
}
js()  { printf '"%s"' "$(json_escape "$1")"; }                       # string
jsn() { if [ -n "${1:-}" ]; then js "$1"; else printf 'null'; fi; }  # string or null when empty
jn()  { if [[ ${1:-} =~ ^-?[0-9]+$ ]]; then printf '%s' "$1"; else printf 'null'; fi; }
jb()  { if [ "${1:-}" = true ]; then printf 'true'; else printf 'false'; fi; }
json_strings() { # array of strings from the arguments
    local first=1 s
    printf '['
    for s in "$@"; do (( first )) || printf ','; first=0; js "$s"; done
    printf ']'
}
json_join() { # array from ready-made JSON values
    local IFS=,
    printf '[%s]' "$*"
}

sha256_file() { local h; h=$(sha256sum -- "$1") || return 1; printf '%s' "${h%% *}"; }

# Letters and digits without look-alikes. Used for passwords (no ';' or '=', so they never split a connection string).
random_token() { # <length>
    local n=$1 t='' chunk
    while (( ${#t} < n )); do
        chunk=$(head -c 512 /dev/urandom | LC_ALL=C tr -dc 'A-HJ-NP-Za-km-z2-9') || return 1
        t+=$chunk
    done
    printf '%s' "${t:0:n}"
}

# Output-safety scan: print, one per line and sorted, the files under the given paths that contain any value listed in
# <secrets-file>, and the files and folders whose name below a given path holds one (everything inside such a folder
# too). Never prints a value of its own. Returns 0 when the scan completed (with or without matches), 2 when it could not.
scan_for_secrets() { # <secrets-file> <path>...
    local secrets=$1 out='' names n p rc=0; shift
    [ -s "$secrets" ] || return 0
    grep -q -x '' "$secrets" && return 2     # an empty pattern would match everything: treat as a broken list
    out=$(grep -rlF -f "$secrets" -- "$@" 2>/dev/null) || rc=$?
    [ "$rc" -le 1 ] || return 2
    for p in "$@"; do
        [ -d "$p" ] || continue
        names=$(find "$p" -mindepth 1 -printf '%P\n') || return 2
        rc=0; names=$(grep -F -f "$secrets" <<< "$names") || rc=$?
        [ "$rc" -le 1 ] || return 2
        while IFS= read -r n; do [ -z "$n" ] || out+=$'\n'"$p/$n"; done <<< "$names"
    done
    [ -z "$out" ] || LC_ALL=C sort -u <<< "$out" | sed '/^$/d'
}
