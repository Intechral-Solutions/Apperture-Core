#!/usr/bin/env bash
# Apperture development runner: builds and tests a Core checkout in disposable containers from a Linux workstation
# (Debian WSL 2), with run-owned SQL Server and SFTP fixtures. The host needs bash, git, flock, coreutils and the Docker
# CLI; compilers, tests and PowerShell run in containers. See README.md in this folder.
#
#   runner.sh local    --run <id> [--checkout <dir>] [--project <csproj>] --filter <expr> [--fixtures|--browser] [--no-build]
#                      [--honesty] [--configuration Release|Debug] [--verdict-out <file>]     local iteration, never evidence
#   runner.sh rerun    --run <id> [--filter <expr>] [--project <csproj>] [--no-build] [--verdict-out <file>]
#   runner.sh verify   --run <id> --checkout <dir> --commit <sha> --tree <sha> --suite solution|browser [--verdict-out <file>]
#   runner.sh teardown --run <id>
#   runner.sh status   --run <id>
#
# Exit codes: 0 pass, 1 fail, 2 refused (nothing started), 3 error (infrastructure, evidence or cleanup), 129/130/143
# interrupted. The attempt's verdict.json repeats the code.
# shellcheck disable=SC2015  # "test && test || refuse" is deliberate: refuse when either test fails
set -Eeuo pipefail
shopt -s inherit_errexit
umask 077
export LC_ALL=C
# A reader of the runner's output that goes away must not kill the runner with SIGPIPE: the terminal write then fails
# with EPIPE and is dropped (lib/common.sh, to_terminal). Commands the runner starts get SIGPIPE at its default.
trap : PIPE

RUNNER_DIR=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd -P)
RUNNER_CMD="$RUNNER_DIR/runner.sh"
# shellcheck source=lib/common.sh
. "$RUNNER_DIR/lib/common.sh"
# shellcheck source=lib/source.sh
. "$RUNNER_DIR/lib/source.sh"
# shellcheck source=lib/engine.sh
. "$RUNNER_DIR/lib/engine.sh"

readonly BROWSER_PROJECT='tests/Apperture.BrowserTests/Apperture.BrowserTests.csproj'
readonly HONESTY_PROJECT='tests/Apperture.IntegrationTests/Apperture.IntegrationTests.csproj'

# ---- state of this invocation ------------------------------------------------------------------------------------
PRIMARY_EXIT=0; REASONS=(); WARNINGS=(); STEP_RECORDS=(); CHILD_PID=''; CURRENT_STEP=''; CURRENT_PHASE='start'
ATTEMPT_ACTIVE=false; FINALIZING=false; FINAL_DONE=false; INTERRUPTED=''; FINAL_EXIT=0
RUNNER_IMAGE_ID=''; RUNNER_IMAGE_TAG=''; RUNNER_INPUTS_SHA256=''; RUNNER_SDK=''; BROWSER_IMAGE_ID=''
SQL_IMAGE_ID=''; SFTP_IMAGE_ID=''; FIXTURES_USED=false; FIXTURES_READY=false; FIXTURE_SFTP=false
SQL_HOSTNAME=''; SQL_IDENTITY=''; SQL_READY_SECONDS_TAKEN=''; SFTP_BANNER=''
TESTS_JSON='null'; HONESTY_JSON='null'; AFTER_JSON='null'; SAFETY_STATUS='not-run'; QUARANTINED=(); RECORD_WITHHELD=false
CLEANUP_STATUS='not-run'; CLEANUP_ACTIONS=(); CLEANUP_PROBLEMS=(); ABNORMAL_EXITS=(); FIXTURES_STARTED=(); TEARDOWN_SEEN=()
SRC_COMMIT=''; SRC_TREE=''; SRC_TRACKED_CHANGES=''; SRC_UNTRACKED=''; SRC_HIDDEN=0; SRC_WORKING_SHA256=''; SRC_GIT_DIR=''; SRC_ALTERNATES=''
MODE=''; SUITE=''; RUN_ID=''; CHECKOUT=''; PROJECT=''; FILTER=''; FILTER_SET=false; NO_BUILD=false; FIXTURES=false
BROWSER=false; HONESTY=false; CONFIGURATION='Release'; EXPECT_COMMIT=''; EXPECT_TREE=''; VERDICT_OUT=''

fail() { # <exit-code> <reason>: the first failure decides the exit code; later ones are added to the reasons
    REASONS+=("$2")
    if [ "$PRIMARY_EXIT" -eq 0 ]; then PRIMARY_EXIT=$1; fi
}

refuse() { # before an attempt exists: nothing was started, nothing to clean up
    to_terminal 2 "[runner] REFUSED: $*"
    if [ -n "$VERDICT_OUT" ]; then
        printf '{"schema":"apperture-dev-runner/verdict/v1","runId":%s,"attempt":null,"mode":%s,"verdict":"refused","exitCode":2,"reasons":%s,"endedUtc":%s}\n' \
            "$(jsn "$RUN_ID")" "$(jsn "$MODE")" "$(json_strings "$*")" "$(js "$(utc_now)")" > "$VERDICT_OUT" || true
    fi
    exit "$EXIT_REFUSED"
}

usage() { to_terminal "${1:-1}" "$(sed -n '2,15p' "$RUNNER_CMD" | sed 's/^# \{0,1\}//')"; } # [1|2]

# ---- arguments and preconditions ---------------------------------------------------------------------------------
allowed_option() { # <option>: each command accepts only its own options, so nothing is silently ignored
    case "$MODE:$1" in
        local:--run|local:--checkout|local:--project|local:--filter|local:--fixtures|local:--browser|local:--honesty) ;;
        local:--no-build|local:--configuration|local:--verdict-out) ;;
        rerun:--run|rerun:--filter|rerun:--project|rerun:--no-build|rerun:--verdict-out) ;;
        verify:--run|verify:--checkout|verify:--commit|verify:--tree|verify:--suite|verify:--verdict-out) ;;
        teardown:--run|status:--run) ;;
        *) return 1 ;;
    esac
}

parse_args() {
    [ $# -gt 0 ] || { usage 2; exit "$EXIT_REFUSED"; }
    MODE=$1; shift
    case "$MODE" in
        local|rerun|verify|teardown|status) ;;
        -h|--help|help) usage; exit 0 ;;
        *) usage 2; local cmd=$MODE; MODE=''; refuse "unknown command '$cmd'" ;;
    esac
    while [ $# -gt 0 ]; do
        allowed_option "$1" || refuse "'$1' is not an option of $MODE"
        case "$1" in
            --no-build) NO_BUILD=true; shift; continue ;;
            --fixtures) FIXTURES=true; shift; continue ;;
            --browser)  BROWSER=true; shift; continue ;;
            --honesty)  HONESTY=true; shift; continue ;;
        esac
        [ $# -ge 2 ] || refuse "option $1 needs a value"
        case "$1" in
            --run) RUN_ID=$2 ;;
            --checkout) CHECKOUT=$2 ;;
            --project) PROJECT=$2 ;;
            --filter) FILTER=$2; FILTER_SET=true ;;
            --configuration) CONFIGURATION=$2 ;;
            --commit) EXPECT_COMMIT=$2 ;;
            --tree) EXPECT_TREE=$2 ;;
            --suite) SUITE=$2 ;;
            --verdict-out) VERDICT_OUT=$2 ;;
            *) refuse "unknown option $1" ;;
        esac
        shift 2
    done
    [[ $RUN_ID =~ ^[a-z0-9]+(-[a-z0-9]+)*$ ]] && [ ${#RUN_ID} -le 32 ] \
        || refuse "--run must be 1-32 characters of a-z and 0-9, with single hyphens between them (got '$RUN_ID')"
}

check_pins() { # <name>...: each must be a digest reference
    local n
    for n in "$@"; do
        [[ ${!n:-} =~ ^[a-z0-9./_-]+(:[A-Za-z0-9._-]+)?@sha256:[0-9a-f]{64}$ ]] || refuse "runner.conf: $n is missing or not pinned by digest"
    done
}

preconditions() {
    local t fs
    for t in docker git flock sha256sum timeout stat find xargs; do command -v "$t" > /dev/null || refuse "host tool '$t' is missing"; done
    # shellcheck source=runner.conf
    . "$RUNNER_DIR/runner.conf"
    check_pins RUNNER_BASE_IMAGE
    [[ ${RUNNER_UBUNTU_SNAPSHOT:-} =~ ^[0-9]{8}T[0-9]{6}Z$ ]] || refuse "runner.conf: RUNNER_UBUNTU_SNAPSHOT is missing or malformed"
    RUNNER_HOME=${APPERTURE_RUNNER_HOME:-${XDG_STATE_HOME:-$HOME/.local/state}/apperture-runner}
    mkdir -p "$RUNNER_HOME/runs"
    fs=$(stat -f -c %T "$RUNNER_HOME")
    case "$fs" in v9fs|9p|drvfs|fuseblk|cifs|smb2) refuse "runner home $RUNNER_HOME is on $fs; credentials need a Linux filesystem (set APPERTURE_RUNNER_HOME)" ;; esac
    RUN_DIR="$RUNNER_HOME/runs/$RUN_ID"; STATE_DIR="$RUN_DIR/state"
    # Local iterations share one package folder, so a new run neither downloads nor stores its own copy. A verification
    # restores into its own empty folder, which is deleted when it ends. NuGet locks its folders through
    # the scratch folder, so runs that share packages must share that too.
    if [ "$MODE" = verify ]; then PACKAGE_CACHE=run-owned; PACKAGES_DIR="$RUN_DIR/nuget"; SCRATCH_DIR="$RUN_DIR/nuget-scratch"
    else PACKAGE_CACHE=shared; PACKAGES_DIR="$RUNNER_HOME/packages/nuget"; SCRATCH_DIR="$RUNNER_HOME/packages/scratch"; fi
    PREFIX="apperture-runner-$RUN_ID--"; NET_NAME="${PREFIX}net"; SQL_NAME="${PREFIX}sql"; SFTP_NAME="${PREFIX}sftp"
    UIDGID="$(id -u):$(id -g)"
    [ "$MODE" = teardown ] || [ "$MODE" = status ] && return 0
    DOCKER_SERVER=$(docker version --format '{{.Server.Version}}' 2>/dev/null) || refuse "the Docker engine is not reachable"
}

# Refuse when anything of this run already exists in Docker (a leftover attempt, or another owner using the names).
no_docker_leftovers() {
    local found
    # Every listing must succeed (a chain, not a group whose status is its last command); awk filters without failing.
    found=$(docker ps -a --filter "label=$LABEL_KEY=$RUN_ID" --format '{{.Names}}' \
        && docker network ls --filter "label=$LABEL_KEY=$RUN_ID" --format '{{.Name}}' \
        && docker ps -a --format '{{.Names}}' | awk -v p="$PREFIX" 'index($0, p)' \
        && docker network ls --format '{{.Name}}' | awk -v p="$PREFIX" 'index($0, p)') || refuse "cannot list Docker resources"
    found=$(printf '%s\n' "$found" | sort -u | tr '\n' ' ')
    [ -z "${found// /}" ] || refuse "Docker resources for run '$RUN_ID' already exist ($found); run '$RUNNER_CMD teardown --run $RUN_ID' or choose a new run ID"
}

check_project() {
    [ -n "$PROJECT" ] || refuse "--project is required with --filter (one test project, so a filter that matches nothing fails)"
    case "$PROJECT" in /*|*..*) refuse "--project must be a path inside the checkout without '..'" ;; esac
    [[ $PROJECT == *.csproj ]] && [ -f "$CHECKOUT/$PROJECT" ] || refuse "--project '$PROJECT' is not a .csproj in the checkout"
}

check_browser_pin() {
    local v
    check_pins BROWSER_IMAGE
    v=$(checkout_playwright_version "$CHECKOUT")
    [ "v$v-noble" = "$BROWSER_IMAGE_TAG" ] \
        || refuse "the checkout pins Microsoft.Playwright '${v:-none}' but runner.conf pins the browser image $BROWSER_IMAGE_TAG; update BROWSER_IMAGE (README.md, 'Updating a pin')"
}

validate_local() {
    local msg target
    target=${CHECKOUT:-$(cd "$RUNNER_DIR/../../.." && pwd -P)}
    msg=$(checkout_resolve "$target") || refuse "$msg"
    checkout_resolve "$target" > /dev/null
    case "$CONFIGURATION" in Release|Debug) ;; *) refuse "--configuration must be Release or Debug" ;; esac
    if [ "$FILTER_SET" = true ] && [ -z "${FILTER//[[:space:]]/}" ]; then refuse "--filter is empty: a focused run needs a filter"; fi
    [[ $FILTER != *[[:cntrl:]]* ]] || refuse "--filter contains control characters"
    [ "$FILTER_SET" = true ] || [ "$HONESTY" = true ] || refuse "nothing to do: give --filter (focused tests) and/or --honesty"
    if [ "$BROWSER" = true ]; then
        [ "$HONESTY" = false ] || refuse "--browser and --honesty use different images; run them separately"
        [ "$FIXTURES" = false ] || refuse "--browser starts its own SQL fixture; do not add --fixtures"
        PROJECT=${PROJECT:-$BROWSER_PROJECT}
        check_browser_pin
    fi
    [ "$FILTER_SET" = false ] || check_project
    # Without its packages a built test project runs no tests: say so before starting. A run that still has a package
    # folder of its own was built before local runs shared one.
    if [ "$NO_BUILD" = true ] && { [ -d "$RUN_DIR/nuget" ] || ! compgen -G "$PACKAGES_DIR/*" > /dev/null; }; then
        refuse "--no-build needs the packages of the build in the shared folder $PACKAGES_DIR: run once without --no-build"
    fi
    if [ "$HONESTY" = true ] && [ "$CONFIGURATION" != Release ]; then refuse "--honesty checks the Release build: use --configuration Release"; fi
    if [ "$FIXTURES" = true ] || [ "$BROWSER" = true ]; then
        [ -n "${SQL_IMAGE:-}" ] || refuse "fixture-config-missing: runner.conf has no SQL_IMAGE"
        check_pins SQL_IMAGE
        if [ "$BROWSER" = false ]; then [ -n "${SFTP_IMAGE:-}" ] || refuse "fixture-config-missing: runner.conf has no SFTP_IMAGE"; check_pins SFTP_IMAGE; fi
    fi
    [ "$(git_ro -C "$CHECKOUT" rev-parse --git-dir)" = .git ] || warn "the checkout's .git is not a folder (worktree?): git inside the containers cannot read it"
}

validate_verify() {
    local msg problems=() ignored
    [ -n "$CHECKOUT" ] || refuse "verify needs --checkout"
    msg=$(checkout_resolve "$CHECKOUT") || refuse "$msg"
    checkout_resolve "$CHECKOUT" > /dev/null
    [[ $EXPECT_COMMIT =~ ^[0-9a-f]{40}$ ]] || refuse "--commit must be a full 40-character commit ID"
    [[ $EXPECT_TREE =~ ^[0-9a-f]{40}$ ]] || refuse "--tree must be a full 40-character tree ID"
    case "$SUITE" in solution|browser) ;; *) refuse "--suite must be solution or browser" ;; esac
    if [ "$FILTER_SET" = true ] || [ -n "$PROJECT" ] || [ "$NO_BUILD" = true ] || [ "$FIXTURES" = true ] || [ "$BROWSER" = true ] \
        || [ "$HONESTY" = true ] || [ "$CONFIGURATION" != Release ]; then
        refuse "verify takes no selection options: it always runs the whole suite from a clean Release build"
    fi
    source_state "$CHECKOUT" || refuse "cannot read the checkout's git state"
    [ "$SRC_COMMIT" = "$EXPECT_COMMIT" ] || problems+=("HEAD is ${SRC_COMMIT:-none}, expected $EXPECT_COMMIT")
    [ "$SRC_TREE" = "$EXPECT_TREE" ] || problems+=("tree is ${SRC_TREE:-none}, expected $EXPECT_TREE")
    [ "$SRC_TRACKED_CHANGES" -eq 0 ] || problems+=("$SRC_TRACKED_CHANGES tracked file(s) changed")
    [ "$SRC_UNTRACKED" -eq 0 ] || problems+=("$SRC_UNTRACKED untracked file(s)")
    [ "$SRC_HIDDEN" -eq 0 ] || problems+=("$SRC_HIDDEN file(s) hidden from git status (assume-unchanged, skip-worktree or sparse checkout)")
    [ "$SRC_GIT_DIR" = directory ] || problems+=(".git is not a folder: use a normal clone, not a worktree")
    [ "$SRC_ALTERNATES" = no ] || problems+=("the clone borrows objects (alternates): use an independent clone")
    ignored=$(source_ignored_inputs "$CHECKOUT" | head -n 5 | tr '\n' ' ') || ignored='?'
    [ -z "$ignored" ] || problems+=("ignored files that could feed the build (verify needs a fresh clone): $ignored")
    [ ${#problems[@]} -eq 0 ] || refuse "verification inputs do not match: $(printf '%s; ' "${problems[@]}")"
    check_pins SQL_IMAGE
    if [ "$SUITE" = browser ]; then BROWSER=true; check_browser_pin; else check_pins SFTP_IMAGE; fi
}

# ---- one attempt -------------------------------------------------------------------------------------------------
# shellcheck disable=SC2317  # invoked by trap
on_signal() {
    local sig=$1 code=$EXIT_SIGTERM
    case "$sig" in INT) code=$EXIT_SIGINT ;; HUP) code=$EXIT_SIGHUP ;; esac
    if [ "$FINALIZING" = true ]; then WARNINGS+=("SIG$sig received during cleanup; cleanup continued"); return 0; fi
    [ "$ATTEMPT_ACTIVE" = true ] || exit "$code"
    INTERRUPTED=$sig
    fail "$code" "interrupted: SIG$sig during ${CURRENT_PHASE}${CURRENT_STEP:+ (step $CURRENT_STEP)}"
    finalize
    exit "$FINAL_EXIT"
}

# shellcheck disable=SC2317  # invoked by trap
on_exit() {
    local st=$?
    [ "$ATTEMPT_ACTIVE" = true ] && [ "$FINAL_DONE" = false ] || return 0
    if [ "$FINALIZING" = true ]; then
        # finalize itself stopped on a failed command. It is never started again: a second pass would tear down, scan
        # and record over its own partial work and append to the ledger again. The first failure keeps its code;
        # otherwise the attempt is an error.
        [ "$PRIMARY_EXIT" -ne 0 ] || PRIMARY_EXIT=$EXIT_ERROR
        warn "finalize stopped unexpectedly (status $st) during $CURRENT_PHASE: the records of attempt $ATTEMPT are incomplete and are not a result. Remove what is left with: $RUNNER_CMD teardown --run $RUN_ID"
        exit "$PRIMARY_EXIT"
    fi
    # Reaching here before finalize started always means an unexpected stop, whatever the last status was.
    [ "$PRIMARY_EXIT" -ne 0 ] || fail "$EXIT_ERROR" "internal-error: the runner stopped unexpectedly (status $st) during $CURRENT_PHASE"
    finalize
    exit "$FINAL_EXIT"
}

# shellcheck disable=SC2154  # T_* are set by read_kv
summarize_tests() { # <expected-assemblies-csv> <require-every-file-selected:true|false>
    local args=(-Trx -ResultsDirectory /attempt/results/test -OutJson /attempt/evidence/trx-summary.json -OutKv /attempt/evidence/trx-summary.kv)
    [ -z "$1" ] || args+=(-ExpectedAssemblies "$1")
    [ "$2" = false ] || args+=(-RequireEveryFileSelected)
    if ! helper "$LOG_DIR/helper.log" "${args[@]}"; then fail "$EXIT_ERROR" "evidence-incomplete: the TRX summary failed (log logs/helper.log)"; return 1; fi
    read_kv "$EVID_DIR/trx-summary.kv" T_ verdict files total executed passed failed skipped errors reason \
        || { fail "$EXIT_ERROR" "evidence-incomplete: no TRX summary"; return 1; }
    TESTS_JSON=$(printf '{"summary":"trx-summary.json","verdict":%s,"files":%s,"total":%s,"executed":%s,"passed":%s,"failed":%s,"skipped":%s,"errors":%s}' \
        "$(js "$T_verdict")" "$(jn "$T_files")" "$(jn "$T_total")" "$(jn "$T_executed")" "$(jn "$T_passed")" "$(jn "$T_failed")" "$(jn "$T_skipped")" "$(jn "$T_errors")")
    say "tests: ${T_executed:-0} executed, ${T_passed:-0} passed, ${T_failed:-0} failed, ${T_skipped:-0} skipped (${T_files:-0} result file(s)) -> $T_verdict"
}

# Decide a test step from its exit code and its result files together; neither alone is trusted.
# shellcheck disable=SC2154  # T_* are set by read_kv
judge_tests() { # <step-exit>
    local rc=$1
    case "$T_verdict" in
        pass) [ "$rc" -eq 0 ] || step_failed test "$rc" "test-run-failed: the result files pass but dotnet test failed" ;;
        fail) fail "$EXIT_FAIL" "tests-failed: $T_failed failed, $T_errors errored or not passing" ;;
        no-tests) fail "$EXIT_FAIL" "zero-executed: no test executed (check --project and --filter)" ;;
        *) if [ "$rc" -ne 0 ]; then step_failed test "$rc" "test-run-failed"; fi
            fail "$EXIT_ERROR" "evidence-incomplete: ${T_reason:-the result files are missing or inconsistent}" ;;
    esac
}

# shellcheck disable=SC2154  # H_* are set by read_kv
run_honesty() {
    local rc=0 out="artifacts/apperture-runner/$RUN_ID-a$ATTEMPT/sql-execution-honesty"
    run_step honesty "$RUNNER_IMAGE_ID" "$TIMEOUT_HONESTY" -- \
        pwsh -NoProfile -File ./scripts/dev/Test-SqlExecutionHonesty.ps1 -Configuration Release -NoBuild -OutputDirectory "$out" || rc=$?
    mkdir -p "$RESULTS_DIR/honesty"
    cp "$CHECKOUT/$out/sql-honesty-report.json" "$RESULTS_DIR/honesty/" 2>/dev/null || true
    if [ -f "$RESULTS_DIR/honesty/sql-honesty-report.json" ] && helper "$LOG_DIR/helper.log" -Honesty \
            -ReportFile /attempt/results/honesty/sql-honesty-report.json -OutJson /attempt/evidence/honesty.json -OutKv /attempt/evidence/honesty.kv; then
        read_kv "$EVID_DIR/honesty.kv" H_ verdict authoritative discovered executed passed violations || true
        HONESTY_JSON=$(printf '{"report":"honesty.json","exitCode":%s,"verdict":%s,"authoritative":%s,"discovered":%s,"executed":%s,"passedAllowListed":%s,"violations":%s}' \
            "$(jn "$rc")" "$(jsn "$H_verdict")" "$(jb "$H_authoritative")" "$(jn "$H_discovered")" "$(jn "$H_executed")" "$(jn "$H_passed")" "$(jn "$H_violations")")
        say "SQL execution check: ${H_verdict:-?} (authoritative ${H_authoritative:-?}), ${H_executed:-?} executed, ${H_passed:-?} passed without SQL (allow-listed), ${H_violations:-?} violation(s)"
    else
        HONESTY_JSON=$(printf '{"report":null,"exitCode":%s}' "$(jn "$rc")")
        [ "$rc" -ne 0 ] || { fail "$EXIT_ERROR" "evidence-incomplete: the SQL execution check wrote no report"; return 1; }
    fi
    [ "$rc" -eq 0 ] || { step_failed honesty "$rc" "honesty-failed: the SQL execution check did not pass"; return 1; }
    [ "${H_verdict:-}" = PASS ] || { fail "$EXIT_FAIL" "honesty-failed: report verdict '${H_verdict:-none}'"; return 1; }
}

run_tests() { # <image> <timeout> <expected-assemblies> <every-file:true|false> <docker options...> -- <command...>
    local image=$1 limit=$2 expected=$3 every=$4 rc=0; shift 4
    run_step test "$image" "$limit" --env-file "$STATE_DIR/canary.env" -e APPERTURE_TEST_SQL_PROCESS_ENV_ONLY=1 "$@" || rc=$?
    summarize_tests "$expected" "$every" || return 1
    judge_tests "$rc"
    [ "$PRIMARY_EXIT" -eq 0 ]
}

attempt_local() {
    local img=$RUNNER_IMAGE_ID build_target rc=0 envs=()
    [ "$BROWSER" = false ] || img=$BROWSER_IMAGE_ID
    if [ "$NO_BUILD" = false ]; then
        for build_target in ${PROJECT:+"$PROJECT"} $([ "$HONESTY" = true ] && [ "$PROJECT" != "$HONESTY_PROJECT" ] && echo "$HONESTY_PROJECT"); do
            CURRENT_PHASE=build; rc=0
            run_step "build-$(basename "$build_target" .csproj)" "$img" "$TIMEOUT_BUILD" -- dotnet build "$build_target" -c "$CONFIGURATION" \
                "-m:$BUILD_MAX_CPU" -p:UseSharedCompilation=false --disable-build-servers || rc=$?
            [ "$rc" -eq 0 ] || { step_failed build "$rc" "build-failed: $build_target"; return 1; }
        done
    fi
    if [ "$HONESTY" = true ]; then CURRENT_PHASE=honesty; run_honesty || return 1; fi
    [ "$FILTER_SET" = true ] || return 0
    CURRENT_PHASE=fixtures
    if [ "$BROWSER" = true ]; then fixtures_up false || return 1; envs=(--env-file "$STATE_DIR/tests-browser.env" -e APPERTURE_BROWSER_TESTS=1)
    elif [ "$FIXTURES" = true ]; then fixtures_up true || return 1; envs=(--env-file "$STATE_DIR/tests.env"); fi
    CURRENT_PHASE='test'
    run_tests "$img" "$TIMEOUT_TEST_FOCUSED" "" false "${envs[@]}" -- dotnet test "$PROJECT" -c "$CONFIGURATION" --no-build \
        --filter "$FILTER" --logger "trx;LogFileName=test.trx" --results-directory /results/test -- RunConfiguration.TreatNoTestsAsError=true
}

attempt_verify() {
    local rc=0 expected
    if [ "$SUITE" = solution ]; then
        CURRENT_PHASE=restore
        run_step restore "$RUNNER_IMAGE_ID" "$TIMEOUT_RESTORE" -- dotnet restore Apperture.slnx || rc=$?
        [ "$rc" -eq 0 ] || { step_failed restore "$rc" "restore-failed" "$EXIT_ERROR"; return 1; }
        CURRENT_PHASE=build
        run_step build "$RUNNER_IMAGE_ID" "$TIMEOUT_BUILD" -- dotnet build Apperture.slnx -c Release --no-restore "-m:$BUILD_MAX_CPU" \
            -p:UseSharedCompilation=false --disable-build-servers || rc=$?
        [ "$rc" -eq 0 ] || { step_failed build "$rc" "build-failed"; return 1; }
        CURRENT_PHASE=honesty; run_honesty || return 1
        CURRENT_PHASE=fixtures; fixtures_up true || return 1
        expected=$(solution_test_assemblies "$CHECKOUT" | paste -sd, -)
        [ -n "$expected" ] || { fail "$EXIT_ERROR" "evidence-incomplete: no test project found in Apperture.slnx"; return 1; }
        CURRENT_PHASE='test'
        run_tests "$RUNNER_IMAGE_ID" "$TIMEOUT_TEST_SOLUTION" "$expected" true --env-file "$STATE_DIR/tests.env" -- \
            dotnet test Apperture.slnx -c Release --no-build --verbosity normal --logger trx --results-directory /results/test || return 1
    else
        CURRENT_PHASE=restore
        run_step restore "$BROWSER_IMAGE_ID" "$TIMEOUT_RESTORE" -- dotnet restore "$BROWSER_PROJECT" || rc=$?
        [ "$rc" -eq 0 ] || { step_failed restore "$rc" "restore-failed" "$EXIT_ERROR"; return 1; }
        CURRENT_PHASE=build
        run_step build "$BROWSER_IMAGE_ID" "$TIMEOUT_BUILD" -- dotnet build "$BROWSER_PROJECT" -c Release --no-restore "-m:$BUILD_MAX_CPU" \
            -p:UseSharedCompilation=false --disable-build-servers || rc=$?
        [ "$rc" -eq 0 ] || { step_failed build "$rc" "build-failed"; return 1; }
        CURRENT_PHASE=fixtures; fixtures_up false || return 1
        CURRENT_PHASE='test'
        run_tests "$BROWSER_IMAGE_ID" "$TIMEOUT_TEST_BROWSER" Apperture.BrowserTests true --env-file "$STATE_DIR/tests-browser.env" \
            -e APPERTURE_BROWSER_TESTS=1 -- dotnet test "$BROWSER_PROJECT" -c Release --no-build --verbosity normal \
            --logger "trx;LogFileName=browser-security.trx" --results-directory /results/test || return 1
    fi
}

verify_after() { # the checkout must still be the pinned, clean tree
    local before_untracked=$SRC_UNTRACKED before_sha=$SRC_WORKING_SHA256 c=$SRC_COMMIT t=$SRC_TREE
    source_state "$CHECKOUT" || { fail "$EXIT_ERROR" "source-unreadable after the run"; return 0; }
    AFTER_JSON=$(printf '{"commit":%s,"tree":%s,"trackedChanges":%s,"untracked":%s}' "$(jsn "$SRC_COMMIT")" "$(jsn "$SRC_TREE")" \
        "$(jn "$SRC_TRACKED_CHANGES")" "$(jn "$SRC_UNTRACKED")")
    if [ "$SRC_COMMIT" != "$c" ] || [ "$SRC_TREE" != "$t" ] || [ "$SRC_TRACKED_CHANGES" -ne 0 ] || [ "$SRC_HIDDEN" -ne 0 ]; then
        fail "$EXIT_FAIL" "source-changed-during-run: HEAD, tree or tracked files differ after the run"
    elif [ "$SRC_UNTRACKED" -ne "$before_untracked" ] || [ "$SRC_WORKING_SHA256" != "$before_sha" ]; then
        fail "$EXIT_FAIL" "source-changed-during-run: the working state changed ($SRC_UNTRACKED untracked file(s) after the run)"
    fi
    SRC_COMMIT=$c; SRC_TREE=$t; SRC_WORKING_SHA256=$before_sha
}

start_attempt() {
    local n=0 d
    for d in "$RUN_DIR"/attempts/*/; do [ -d "$d" ] && n=$(( n + 1 )); done
    ATTEMPT=$(( n + 1 ))
    ATTEMPT_DIR="$RUN_DIR/attempts/$ATTEMPT"
    mkdir -p "$RUN_DIR/attempts" "$STATE_DIR"
    mkdir "$ATTEMPT_DIR" || refuse "attempt $ATTEMPT of run $RUN_ID already exists"
    LOG_DIR="$ATTEMPT_DIR/logs"; RESULTS_DIR="$ATTEMPT_DIR/results"; EVID_DIR="$ATTEMPT_DIR/evidence"
    mkdir -p "$LOG_DIR" "$RESULTS_DIR" "$EVID_DIR"
    START_EPOCH=$(epoch_now); STARTED_UTC=$(utc_now)
    ATTEMPT_ACTIVE=true
    trap 'on_signal INT' INT
    trap 'on_signal TERM' TERM
    trap 'on_signal HUP' HUP
    CANARY="ARC$(random_token 29)"
    printf '%s\n' "$CANARY" > "$STATE_DIR/secrets.lst"; load_secrets "$STATE_DIR/secrets.lst"
    printf 'APPERTURE_RUNNER_OUTPUT_CANARY=%s\n' "$CANARY" > "$STATE_DIR/canary.env"
    runner_identity "$EVID_DIR/runner-files.sha256" || fail "$EXIT_ERROR" "runner-identity: cannot hash the runner files"
    source_state "$CHECKOUT" || fail "$EXIT_ERROR" "source-unreadable"
    if [ "$MODE" = verify ]; then
        say "run $RUN_ID attempt $ATTEMPT: VERIFICATION of $SUITE at $SRC_COMMIT (tree $SRC_TREE), checkout $CHECKOUT"
    else
        say "run $RUN_ID attempt $ATTEMPT: LOCAL ITERATION, not evidence. Checkout $CHECKOUT at ${SRC_COMMIT:0:12} with $SRC_TRACKED_CHANGES changed and $SRC_UNTRACKED untracked file(s) (working state ${SRC_WORKING_SHA256:0:12})"
    fi
}

run_attempt() {
    [ "$PRIMARY_EXIT" -eq 0 ] || return 0
    CURRENT_PHASE=image; runner_image_build || return 0
    if [ "$BROWSER" = true ]; then
        BROWSER_IMAGE_ID=$(pinned_image_id "$BROWSER_IMAGE" "$LOG_DIR/image-browser.log") \
            || { fail "$EXIT_ERROR" "image-pull-failed: $BROWSER_IMAGE"; return 0; }
    fi
    CURRENT_PHASE=network; network_create || return 0
    if [ "$MODE" = verify ]; then attempt_verify || true; verify_after; else attempt_local || true; fi
}

# ---- finalize: scan, clean up, write records ---------------------------------------------------------------------
verdict_word() {
    case $1 in 0) echo pass ;; 1) echo fail ;; 2) echo refused ;; 129|130|143) echo interrupted ;; *) echo error ;; esac
}

write_records() {
    local ended secs verdict mode_word evidence=false record=$EVID_DIR/attempt.json
    # Once the final output-safety check has rejected attempt.json, no later rewrite of the records may bring it back.
    [ "$RECORD_WITHHELD" = false ] || record=/dev/null
    ended=$(utc_now); secs=$(( $(epoch_now) - START_EPOCH ))
    FINAL_EXIT=$PRIMARY_EXIT; verdict=$(verdict_word "$FINAL_EXIT")
    if [ "$MODE" = verify ]; then mode_word=verification; evidence=true; else mode_word=local-iteration; SUITE=focused; fi
    local images fixtures source
    images=$(printf '{"runner":{"localImageId":%s,"tag":%s,"inputsSha256":%s,"base":%s,"ubuntuSnapshot":%s,"sdk":%s,"registryDigest":null},"browser":%s,"sql":%s,"sftp":%s}' \
        "$(jsn "$RUNNER_IMAGE_ID")" "$(jsn "$RUNNER_IMAGE_TAG")" "$(jsn "$RUNNER_INPUTS_SHA256")" "$(js "$RUNNER_BASE_IMAGE")" \
        "$(js "$RUNNER_UBUNTU_SNAPSHOT")" "$(jsn "$RUNNER_SDK")" \
        "$([ "$BROWSER" = true ] && printf '{"reference":%s,"tag":%s,"localImageId":%s}' "$(js "$BROWSER_IMAGE")" "$(js "$BROWSER_IMAGE_TAG")" "$(jsn "$BROWSER_IMAGE_ID")" || printf null)" \
        "$([ "$FIXTURES_USED" = true ] && printf '{"reference":%s,"localImageId":%s}' "$(js "$SQL_IMAGE")" "$(jsn "$SQL_IMAGE_ID")" || printf null)" \
        "$([ "$FIXTURE_SFTP" = true ] && printf '{"reference":%s,"localImageId":%s}' "$(js "$SFTP_IMAGE")" "$(jsn "$SFTP_IMAGE_ID")" || printf null)")
    fixtures=null
    if [ "$FIXTURES_USED" = true ]; then
        fixtures=$(printf '{"network":%s,"ready":%s,"sqlContainer":%s,"sqlServerName":%s,"sqlIdentity":%s,"sqlReadySeconds":%s,"sftpContainer":%s,"sftpBanner":%s,"publishedPorts":0,"mounts":0}' \
            "$(js "$NET_NAME")" "$(jb "$FIXTURES_READY")" "$(js "$SQL_NAME")" "$(jsn "$SQL_HOSTNAME")" "$(jsn "$SQL_IDENTITY")" \
            "$(jn "$SQL_READY_SECONDS_TAKEN")" "$([ "$FIXTURE_SFTP" = true ] && js "$SFTP_NAME" || printf null)" "$(jsn "$SFTP_BANNER")")
    fi
    source=$(printf '{"checkout":%s,"commit":%s,"tree":%s,"trackedChanges":%s,"untracked":%s,"workingStateSha256":%s,"gitDir":%s,"alternates":%s,"expected":%s,"after":%s}' \
        "$(js "$CHECKOUT")" "$(jsn "$SRC_COMMIT")" "$(jsn "$SRC_TREE")" "$(jn "$SRC_TRACKED_CHANGES")" "$(jn "$SRC_UNTRACKED")" \
        "$(jsn "$SRC_WORKING_SHA256")" "$(jsn "$SRC_GIT_DIR")" "$(jsn "$SRC_ALTERNATES")" \
        "$([ "$MODE" = verify ] && printf '{"commit":%s,"tree":%s}' "$(js "$EXPECT_COMMIT")" "$(js "$EXPECT_TREE")" || printf null)" "$AFTER_JSON")
    {
        printf '{"schema":"apperture-dev-runner/attempt/v1","runId":%s,"attempt":%s,"mode":%s,"evidence":%s,"suite":%s,' \
            "$(js "$RUN_ID")" "$ATTEMPT" "$(js "$mode_word")" "$evidence" "$(js "$SUITE")"
        printf '"verdict":%s,"exitCode":%s,"reasons":%s,"warnings":%s,"interrupted":%s,' "$(js "$verdict")" "$FINAL_EXIT" \
            "$(json_strings "${REASONS[@]}")" "$(json_strings "${WARNINGS[@]}")" "$(jsn "$INTERRUPTED")"
        printf '"startedUtc":%s,"endedUtc":%s,"seconds":%s,' "$(js "$STARTED_UTC")" "$(js "$ended")" "$secs"
        printf '"host":{"os":%s,"kernel":%s,"dockerServer":%s,"uid":%s},' "$(js "$(. /etc/os-release 2>/dev/null; echo "${PRETTY_NAME:-unknown}")")" \
            "$(js "$(uname -r)")" "$(jsn "${DOCKER_SERVER:-}")" "$(js "$UIDGID")"
        printf '"runner":{"filesSha256":%s,"manifest":"runner-files.sha256","gitCommit":%s,"gitModified":%s},' \
            "$(jsn "${RUNNER_FILES_SHA256:-}")" "$(jsn "${RUNNER_GIT_COMMIT:-}")" "$(js "${RUNNER_GIT_MODIFIED:-unknown}")"
        printf '"selection":{"project":%s,"filter":%s,"configuration":%s,"noBuild":%s,"fixtures":%s,"browser":%s,"honesty":%s},' \
            "$(jsn "$PROJECT")" "$([ "$FILTER_SET" = true ] && js "$FILTER" || printf null)" "$(js "$CONFIGURATION")" "$(jb "$NO_BUILD")" \
            "$(jb "$FIXTURES")" "$(jb "$BROWSER")" "$(jb "$HONESTY")"
        printf '"packageCache":%s,' "$(js "$PACKAGE_CACHE")"
        printf '"source":%s,"images":%s,"fixtures":%s,"steps":%s,"tests":%s,"honesty":%s,' "$source" "$images" "$fixtures" \
            "$(json_join "${STEP_RECORDS[@]}")" "$TESTS_JSON" "$HONESTY_JSON"
        printf '"outputSafety":{"status":%s,"quarantined":%s},' "$(js "$SAFETY_STATUS")" "$(json_strings "${QUARANTINED[@]}")"
        printf '"cleanup":{"status":%s,"actions":%s,"problems":%s,"abnormalExits":%s}}\n' "$(js "$CLEANUP_STATUS")" \
            "$(json_strings "${CLEANUP_ACTIONS[@]}")" "$(json_strings "${CLEANUP_PROBLEMS[@]}")" "$(json_strings "${ABNORMAL_EXITS[@]}")"
    } > "$record"
    printf '{"schema":"apperture-dev-runner/verdict/v1","runId":%s,"attempt":%s,"mode":%s,"evidence":%s,"suite":%s,"verdict":%s,"exitCode":%s,"reasons":%s,"commit":%s,"tree":%s,"workingStateSha256":%s,"runnerImageId":%s,"runnerFilesSha256":%s,"tests":%s,"cleanup":%s,"endedUtc":%s,"attemptRecord":%s}\n' \
        "$(js "$RUN_ID")" "$ATTEMPT" "$(js "$mode_word")" "$evidence" "$(js "$SUITE")" "$(js "$verdict")" "$FINAL_EXIT" \
        "$(json_strings "${REASONS[@]}")" "$(jsn "$SRC_COMMIT")" "$(jsn "$SRC_TREE")" "$(jsn "$SRC_WORKING_SHA256")" \
        "$(jsn "$RUNNER_IMAGE_ID")" "$(jsn "${RUNNER_FILES_SHA256:-}")" "$TESTS_JSON" "$(js "$CLEANUP_STATUS")" "$(js "$ended")" \
        "$([ "$RECORD_WITHHELD" = false ] && js attempt.json || printf null)" > "$EVID_DIR/verdict.json"
    (cd "$ATTEMPT_DIR" && find evidence logs results -type f ! -name SHA256SUMS -print0 | LC_ALL=C sort -z | xargs -0 -r sha256sum --) \
        > "$EVID_DIR/SHA256SUMS"
}

# Reasons, warnings and probe answers are runner text, but can quote what a container said: withhold any that holds a
# run secret before it is printed or recorded.
redact_secrets() {
    local i v
    [ -s "$STATE_DIR/secrets.lst" ] || return 0
    for i in "${!REASONS[@]}"; do
        if printf '%s\n' "${REASONS[$i]}" | grep -qF -f "$STATE_DIR/secrets.lst"; then REASONS[i]="${REASONS[$i]%%:*}: (detail withheld: it held a run secret)"; fi
    done
    for i in "${!WARNINGS[@]}"; do
        if printf '%s\n' "${WARNINGS[$i]}" | grep -qF -f "$STATE_DIR/secrets.lst"; then WARNINGS[i]='(warning withheld: it held a run secret)'; fi
    done
    for v in SQL_IDENTITY SFTP_BANNER; do
        if printf '%s\n' "${!v}" | grep -qF -f "$STATE_DIR/secrets.lst"; then printf -v "$v" '%s' '(withheld)'; fi
    done
}

finalize() {
    local f matches rc=0 rel q required
    FINALIZING=true; CURRENT_PHASE=finalize
    # 1. Teardown of this run's containers, network and credential files.
    CURRENT_PHASE=teardown
    teardown_resources
    if [ -n "$CHILD_PID" ]; then kill -TERM "$CHILD_PID" 2>/dev/null || true; wait "$CHILD_PID" 2>/dev/null || true; CHILD_PID=''; fi
    remove_run_caches
    # 2. Output safety, after the step processes ended (teardown keeps secrets.lst): any file holding a secret leaves the record.
    CURRENT_PHASE=output-safety
    matches=$(scan_for_secrets "$STATE_DIR/secrets.lst" "$LOG_DIR" "$RESULTS_DIR" "$EVID_DIR") || rc=$?
    if [ "$rc" -ne 0 ]; then SAFETY_STATUS=incomplete; fail "$EXIT_FAIL" "output-safety: the scan could not complete"
    elif [ -n "$matches" ]; then
        # Files move to quarantine/ under their path with the secret withheld. A folder whose name holds one is empty then
        # (all below it matched too) and is removed, deepest first. The record lists both, withheld the same way.
        SAFETY_STATUS=leak; mkdir -p "$ATTEMPT_DIR/quarantine"
        while IFS= read -r f; do
            [ ! -d "$f" ] || continue
            rel=${f#"$ATTEMPT_DIR/"}; mask_secrets rel; QUARANTINED+=("$rel")
            q=$ATTEMPT_DIR/quarantine/${rel//\//__}; while [ -e "$q" ]; do q+=_; done
            mv -- "$f" "$q"
        done <<< "$matches"
        while IFS= read -r f; do
            [ -d "$f" ] || continue
            rel=${f#"$ATTEMPT_DIR/"}/; mask_secrets rel; QUARANTINED+=("$rel")
            rmdir -- "$f"
        done < <(LC_ALL=C sort -r <<< "$matches")
        fail "$EXIT_FAIL" "output-safety: ${#QUARANTINED[@]} output(s) held a run credential or the output canary in content or name; files moved to quarantine/, folders removed, not part of the record"
    else SAFETY_STATUS=clean; fi
    [ "$CLEANUP_STATUS" = complete ] || fail "$EXIT_ERROR" "cleanup-incomplete: $(printf '%s; ' "${CLEANUP_PROBLEMS[@]}")"
    # A fixture that ended on its own, was killed at stop, ran out of memory or vanished makes the result untrustworthy.
    for f in "${FIXTURES_STARTED[@]}"; do
        printf '%s\n' "${TEARDOWN_SEEN[@]}" | grep -qxF -- "$f" || ABNORMAL_EXITS+=("$f was gone before teardown")
    done
    [ ${#ABNORMAL_EXITS[@]} -eq 0 ] || fail "$EXIT_ERROR" "fixture-abnormal-exit: $(printf '%s; ' "${ABNORMAL_EXITS[@]}")"
    cleanup_report
    redact_secrets
    # 3. Records, then an independent check of them in a container when the runner image exists.
    CURRENT_PHASE=records
    write_records
    if [ -n "$RUNNER_IMAGE_ID" ]; then
        required='evidence/attempt.json,evidence/verdict.json,evidence/runner-files.sha256,evidence/toolchain-runner.txt'
        [ "$TESTS_JSON" = null ] || required+=',evidence/trx-summary.json'
        [ "$HONESTY_JSON" = null ] || required+=',evidence/honesty.json'
        # shellcheck disable=SC2154  # C_* are set by read_kv
        if ! helper "$LOG_DIR/evidence-check.log" -Check -AttemptDirectory /attempt -Required "$required" -OutKv /attempt/evidence/check.kv \
                || ! read_kv "$EVID_DIR/check.kv" C_ status problems || [ "$C_status" != ok ]; then
            fail "$EXIT_ERROR" "evidence-incomplete: ${C_problems:-the evidence check did not complete}"
            write_records
        fi
    fi
    # 4. The records themselves must hold no secret; then the secret list goes. A rejected attempt.json stays withheld
    # for the rest of the attempt, and the evidence check that covered it no longer stands.
    if [ -n "$(scan_for_secrets "$STATE_DIR/secrets.lst" "$EVID_DIR" || echo scan-failed)" ]; then
        RECORD_WITHHELD=true; rm -f "$EVID_DIR/attempt.json" "$EVID_DIR/check.kv"
        fail "$EXIT_FAIL" "output-safety: a runner record held a secret and was removed; attempt.json is withheld and its evidence check withdrawn"
        write_records
    fi
    rm -f "$STATE_DIR/secrets.lst"
    CURRENT_PHASE=ledger
    # The ledger line is the last record. If it cannot be written, the records written above must not stand as a pass.
    if ! printf '{"attempt":%s,"verdict":%s,"exitCode":%s,"endedUtc":%s,"record":%s}\n' "$ATTEMPT" "$(js "$(verdict_word "$FINAL_EXIT")")" \
            "$FINAL_EXIT" "$(js "$(utc_now)")" "$(js "attempts/$ATTEMPT/evidence/verdict.json")" >> "$RUN_DIR/attempts.jsonl"; then
        fail "$EXIT_ERROR" "evidence-incomplete: the run ledger attempts.jsonl could not be written"
        write_records
    fi
    [ -z "$VERDICT_OUT" ] || cp "$EVID_DIR/verdict.json" "$VERDICT_OUT" || warn "could not write --verdict-out $VERDICT_OUT"
    if [ "$MODE" != verify ] && [ "$SAFETY_STATUS" = clean ] && [ -f "$LOG_DIR/test.log" ] && [ "$FINAL_EXIT" -ne 0 ]; then
        say "last lines of logs/test.log:"; to_terminal 1 "$(tail -n 25 "$LOG_DIR/test.log" | sed 's/^/    /')"
    fi
    for f in "${REASONS[@]}"; do say "reason: $f"; done
    say "verdict $(verdict_word "$FINAL_EXIT" | tr '[:lower:]' '[:upper:]') (exit $FINAL_EXIT)$([ "$MODE" = verify ] || echo ', local iteration: not evidence') | record $EVID_DIR/verdict.json"
    FINAL_DONE=true
}

# ---- commands ----------------------------------------------------------------------------------------------------
lock_run() {
    exec {LOCK_FD}> "$RUN_DIR/lock"
    flock -n "$LOCK_FD" || refuse "run '$RUN_ID' is in use by another runner process"
}

cmd_teardown() {
    local rec
    [ ! -d "$RUN_DIR" ] || lock_run
    ATTEMPT=teardown; STATE_DIR="$RUN_DIR/state"
    teardown_resources
    [ -z "${LOCK_FD:-}" ] || remove_run_caches    # no lock: the run had no folder when this started
    rm -f "$STATE_DIR/secrets.lst" 2>/dev/null || true
    for rec in "${CLEANUP_ACTIONS[@]}"; do say "$rec"; done
    [ ${#CLEANUP_ACTIONS[@]} -gt 0 ] || [ ${#CLEANUP_PROBLEMS[@]} -gt 0 ] || say "nothing of run $RUN_ID to remove"
    cleanup_report
    if [ -d "$RUN_DIR" ]; then
        printf '{"schema":"apperture-dev-runner/teardown/v1","runId":%s,"utc":%s,"status":%s,"actions":%s,"problems":%s,"abnormalExits":%s}\n' \
            "$(js "$RUN_ID")" "$(js "$(utc_now)")" "$(js "$CLEANUP_STATUS")" "$(json_strings "${CLEANUP_ACTIONS[@]}")" \
            "$(json_strings "${CLEANUP_PROBLEMS[@]}")" "$(json_strings "${ABNORMAL_EXITS[@]}")" >> "$RUN_DIR/teardown.jsonl"
    fi
    say "teardown $CLEANUP_STATUS"
    [ "$CLEANUP_STATUS" = complete ] && exit "$EXIT_PASS" || exit "$EXIT_ERROR"
}

cmd_status() {
    [ -d "$RUN_DIR" ] || say "no workspace for run $RUN_ID"
    [ ! -f "$RUN_DIR/run.env" ] || grep -E '^(MODE|CHECKOUT|PROJECT|SUITE)=' "$RUN_DIR/run.env" | sed 's/^/[runner] /'
    [ ! -f "$RUN_DIR/attempts.jsonl" ] || sed 's/^/[runner] attempt /' "$RUN_DIR/attempts.jsonl"
    say "containers: $(docker ps -a --filter "label=$LABEL_KEY=$RUN_ID" --format '{{.Names}}({{.State}})' | tr '\n' ' ')"
    say "networks: $(docker network ls --filter "label=$LABEL_KEY=$RUN_ID" --format '{{.Name}}' | tr '\n' ' ')"
}

main() {
    parse_args "$@"
    preconditions
    case "$MODE" in
        teardown) cmd_teardown ;;
        status) cmd_status; exit 0 ;;
        rerun)
            [ -f "$RUN_DIR/run.env" ] || refuse "run '$RUN_ID' does not exist; start it with 'local'"
            local o_filter=$FILTER o_fset=$FILTER_SET o_project=$PROJECT o_nobuild=$NO_BUILD
            # shellcheck source=/dev/null
            . "$RUN_DIR/run.env"
            [ "$RUN_MODE" = local ] || refuse "run '$RUN_ID' is a verification run; a retry needs a new run ID so the first result stays as it is"
            [ "$o_fset" = false ] || { FILTER=$o_filter; FILTER_SET=true; }
            [ -z "$o_project" ] || PROJECT=$o_project
            NO_BUILD=$o_nobuild
            validate_local; lock_run; no_docker_leftovers ;;
        local)
            validate_local; no_docker_leftovers
            mkdir -p "$RUNNER_HOME/runs"; mkdir "$RUN_DIR" 2>/dev/null || refuse "run '$RUN_ID' already exists; use 'rerun' to repeat it or choose a new run ID"
            lock_run
            { printf 'RUN_MODE=local\n'; local v; for v in CHECKOUT PROJECT FILTER FILTER_SET CONFIGURATION FIXTURES BROWSER HONESTY; do printf '%s=%q\n' "$v" "${!v}"; done; } > "$RUN_DIR/run.env" ;;
        verify)
            validate_verify; no_docker_leftovers
            mkdir "$RUN_DIR" 2>/dev/null || refuse "run '$RUN_ID' already exists; a verification needs a new run ID"
            lock_run
            printf 'RUN_MODE=verify\nCHECKOUT=%q\nSUITE=%q\n' "$CHECKOUT" "$SUITE" > "$RUN_DIR/run.env" ;;
    esac
    trap on_exit EXIT
    start_attempt
    run_attempt
    finalize
    exit "$FINAL_EXIT"
}

main "$@"
