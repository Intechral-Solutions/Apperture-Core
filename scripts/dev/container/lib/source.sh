# shellcheck shell=bash
# Source checks for runner.sh: which checkout, at which revision, in which state, and the runner's own identity.
# Read-only: nothing here changes a file in the checkout. Sourced only.

# Git without side effects from local configuration: no fsmonitor hook, no external diff or text conversion, no
# optional index lock.
git_ro() { GIT_OPTIONAL_LOCKS=0 git -c core.fsmonitor=false -c core.untrackedCache=false -c diff.external= "$@"; }

# Resolve and check a checkout. Sets CHECKOUT. Prints the problem and returns 1 when it is not usable.
checkout_resolve() { # <path>
    local p=$1 top
    [ -d "$p" ] || { echo "checkout '$p' is not a directory"; return 1; }
    p=$(cd "$p" && pwd -P) || return 1
    top=$(git_ro -C "$p" rev-parse --show-toplevel 2>/dev/null) || { echo "checkout '$p' is not a git working tree"; return 1; }
    [ "$top" = "$p" ] || { echo "checkout '$p' is not the top of its working tree ($top)"; return 1; }
    [ -f "$p/Apperture.slnx" ] || { echo "checkout '$p' has no Apperture.slnx"; return 1; }
    case "$p" in /|"$HOME") echo "checkout '$p' is too broad to mount"; return 1 ;; esac
    [ "$(stat -c %u "$p")" = "$(id -u)" ] || { echo "checkout '$p' is not owned by the current user"; return 1; }
    CHECKOUT=$p
}

# Snapshot the checkout's revision and state into SRC_* variables.
source_state() { # <checkout>
    local c=$1 porcelain
    SRC_COMMIT=$(git_ro -C "$c" rev-parse --verify -q 'HEAD^{commit}') || SRC_COMMIT=''
    SRC_TREE=$(git_ro -C "$c" rev-parse --verify -q 'HEAD^{tree}') || SRC_TREE=''
    porcelain=$(git_ro -C "$c" status --porcelain=v1 --untracked-files=all) || return 1
    SRC_TRACKED_CHANGES=$(printf '%s\n' "$porcelain" | grep -c -v -E '^(\?\?|$)' || true)
    SRC_UNTRACKED=$(printf '%s\n' "$porcelain" | grep -c -E '^\?\?' || true)
    SRC_HIDDEN=$(git_ro -C "$c" ls-files -v | grep -c -v '^H ' || true)
    [ "$(git_ro -C "$c" config --bool core.sparseCheckout 2> /dev/null || true)" != true ] || SRC_HIDDEN=$(( SRC_HIDDEN + 1 ))
    if [ -d "$c/.git" ]; then SRC_GIT_DIR=directory; else SRC_GIT_DIR=file; fi
    if [ -s "$c/.git/objects/info/alternates" ]; then SRC_ALTERNATES=yes; else SRC_ALTERNATES=no; fi
    # Fingerprint of the working state: tracked changes against HEAD plus every untracked, not ignored file's content.
    SRC_WORKING_SHA256=$(
        { git_ro -C "$c" diff --no-ext-diff --no-textconv --binary HEAD --
            (cd "$c" && git_ro ls-files --others --exclude-standard -z | LC_ALL=C sort -z | xargs -0 -r sha256sum --)
        } | sha256sum | cut -d' ' -f1) || return 1
}

# Ignored files and folders, build output included: in a verification any of them could feed the build. Prints one per line.
source_ignored_inputs() { # <checkout>
    local c=$1 line
    git_ro -C "$c" status --porcelain=v1 --ignored=matching --untracked-files=all | while IFS= read -r line; do
        [ "${line:0:3}" = '!! ' ] || continue
        printf '%s\n' "${line:3}"
    done
}

# Identity of the runner itself: a manifest of every runner file and its hash, and the git revision when it has one.
runner_identity() { # <manifest-out>
    local out=$1
    (cd "$RUNNER_DIR" && find . -type f -print0 | LC_ALL=C sort -z | xargs -0 sha256sum --) > "$out" || return 1
    RUNNER_FILES_SHA256=$(sha256_file "$out") || return 1
    RUNNER_GIT_COMMIT=$(git_ro -C "$RUNNER_DIR" rev-parse --verify -q HEAD 2>/dev/null) || RUNNER_GIT_COMMIT=''
    RUNNER_GIT_MODIFIED=unknown
    if [ -n "$RUNNER_GIT_COMMIT" ]; then
        if [ -z "$(git_ro -C "$RUNNER_DIR" status --porcelain=v1 --untracked-files=all -- . 2>/dev/null)" ]; then
            RUNNER_GIT_MODIFIED=false
        else
            RUNNER_GIT_MODIFIED=true
        fi
    fi
}

# Test projects of the solution: projects listed in Apperture.slnx that reference the test SDK. Prints assembly names.
solution_test_assemblies() { # <checkout>
    local c=$1 p
    grep -o 'Path="[^"]*\.csproj"' "$c/Apperture.slnx" | sed 's/^Path="//; s/"$//' | while IFS= read -r p; do
        p=${p//\\//}
        [ -f "$c/$p" ] || continue
        if grep -q -E 'Microsoft\.NET\.Test\.Sdk|<IsTestProject>[[:space:]]*true' "$c/$p"; then
            p=${p##*/}; printf '%s\n' "${p%.csproj}"
        fi
    done
}

# Microsoft.Playwright version pinned by the checkout (Directory.Packages.props), or empty.
checkout_playwright_version() { # <checkout>
    [ -f "$1/Directory.Packages.props" ] || return 0
    sed -n '/<PackageVersion[[:space:]]\{1,\}Include="Microsoft\.Playwright"[[:space:]]\{1,\}Version="/{s/.*Version="\([^"]*\)".*/\1/p;q;}' \
        "$1/Directory.Packages.props"
}
