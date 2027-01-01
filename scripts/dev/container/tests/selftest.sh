#!/usr/bin/env bash
# Self-test for scripts/dev/container/runner.sh. It runs the real runner against tests/fake-docker (a stand-in for the
# Docker CLI) and synthetic git checkouts. Start it with tests/run-selftest.sh, which runs it in a disposable container
# with no network and no Docker socket. Usage: selftest.sh [case-name-substring]
#
# Every runner invocation is checked for its exit code, for agreement between that code, verdict.json and
# --verdict-out, and for every JSON record of the run parsing. Cases then check reasons, records, what reached the
# terminal, and the calls the fake engine received.
# shellcheck disable=SC2015,SC2016  # "a && b || bad" is deliberate; single-quoted $ is literal on purpose
set -uo pipefail
shopt -s nullglob
TESTS=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd -P)
R=$(cd "$TESTS/.." && pwd -P)
WORK=${SELFTEST_WORK:-/tmp/runner-selftest}
ONLY=${1:-}
export LC_ALL=C DOTNET_CLI_TELEMETRY_OPTOUT=1 POWERSHELL_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 HOME=${HOME:-/tmp/home}
export FAKE_DOCKER_DATA=$TESTS/data FAKE_LOCK=$R/image/packages.lock
FAKE_SNAPSHOT=$(sed -n "s/^RUNNER_UBUNTU_SNAPSHOT='\(.*\)'\$/\1/p" "$R/runner.conf"); export FAKE_SNAPSHOT
FOCUS=(--project tests/Sample.Tests/Sample.Tests.csproj --filter 'FullyQualifiedName~Sample.Tests.Calc')
declare -A K=()
C=''; SRC=''; RID=''; RUNNER=''; OUT=''; RC=''; RUNS=0; PID=''; BEFORE=0; COMMIT=''; TREE=''; CASE_OK=true; CASE_MSG=()

# ---- fixtures for all cases ----------------------------------------------------------------------------------------
make_template() { # a minimal Core-shaped git checkout
    local t=$WORK/template pw p
    pw=$(sed -n "s/^BROWSER_IMAGE_TAG='v\(.*\)-noble'\$/\1/p" "$R/runner.conf")
    mkdir -p "$t/src/Sample" "$t/tests/Sample.Tests" "$t/tests/Apperture.BrowserTests" "$t/tests/Apperture.IntegrationTests" "$t/scripts/dev"
    cat > "$t/Apperture.slnx" <<'XML'
<Solution>
  <Folder Name="/src/">
    <Project Path="src/Sample/Sample.csproj" />
  </Folder>
  <Folder Name="/tests/">
    <Project Path="tests/Sample.Tests/Sample.Tests.csproj" />
    <Project Path="tests/Apperture.BrowserTests/Apperture.BrowserTests.csproj" />
  </Folder>
</Solution>
XML
    printf '<Project Sdk="Microsoft.NET.Sdk">\n  <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>\n</Project>\n' > "$t/src/Sample/Sample.csproj"
    for p in Sample.Tests Apperture.BrowserTests Apperture.IntegrationTests; do
        printf '<Project Sdk="Microsoft.NET.Sdk">\n  <ItemGroup><PackageReference Include="Microsoft.NET.Test.Sdk" /></ItemGroup>\n</Project>\n' > "$t/tests/$p/$p.csproj"
    done
    printf '<Project>\n  <ItemGroup>\n    <PackageVersion Include="Microsoft.NET.Test.Sdk" Version="18.0.0" />\n    <PackageVersion Include="Microsoft.Playwright" Version="%s" />\n  </ItemGroup>\n</Project>\n' \
        "$pw" > "$t/Directory.Packages.props"
    printf 'throw "the self-test never runs this script"\n' > "$t/scripts/dev/Test-SqlExecutionHonesty.ps1"
    printf 'bin/\nobj/\nartifacts/\nTestResults/\n.env\n' > "$t/.gitignore"
    printf 'Synthetic checkout for the runner self-test.\n' > "$t/README.md"
    git -C "$t" init -q -b main
    git -C "$t" add -A
    git -C "$t" -c user.name=selftest -c user.email=selftest@example.invalid commit -q -m 'synthetic checkout'
}

write_records_check() { # pwsh: parse every JSON record of a run and report facts about its latest attempt
    cat > "$WORK/records.ps1" <<'PS1'
param([string]$RunDir, [string]$VerdictOut, [string]$OutKv)
$ErrorActionPreference = 'Stop'
$bad = [System.Collections.Generic.List[string]]::new(); $files = @()
if ($RunDir -and (Test-Path -LiteralPath $RunDir)) {
    $files += @(Get-ChildItem -LiteralPath $RunDir -Recurse -File -Include *.json, *.jsonl | Where-Object { $_.FullName -notmatch '/(quarantine|results)/' })
}
if ($VerdictOut -and (Test-Path -LiteralPath $VerdictOut)) { $files += Get-Item -LiteralPath $VerdictOut }
foreach ($f in $files) {
    try {
        if ($f.Extension -eq '.jsonl') { foreach ($l in Get-Content -LiteralPath $f.FullName) { if ($l) { $null = $l | ConvertFrom-Json } } }
        else { $null = Get-Content -LiteralPath $f.FullName -Raw | ConvertFrom-Json }
    } catch { $bad.Add($f.FullName) }
}
$kv = [ordered]@{ jsonFiles = $files.Count; jsonBad = ($bad -join ' ') }
$att = if ($RunDir -and (Test-Path -LiteralPath "$RunDir/attempts")) { Get-ChildItem -LiteralPath "$RunDir/attempts" -Directory | Sort-Object { [int]$_.Name } | Select-Object -Last 1 }
if ($att -and -not $bad.Count) {
    $vf = Join-Path $att.FullName 'evidence/verdict.json'
    if (Test-Path -LiteralPath $vf) {
        $v = Get-Content -LiteralPath $vf -Raw | ConvertFrom-Json
        $kv.attempt = $v.attempt; $kv.exitCode = $v.exitCode; $kv.verdict = $v.verdict; $kv.mode = $v.mode; $kv.evidence = $v.evidence
        $kv.reasons = ($v.reasons -join ' | '); $kv.runnerImageId = $v.runnerImageId
    }
    $af = Join-Path $att.FullName 'evidence/attempt.json'
    if (Test-Path -LiteralPath $af) {
        $a = Get-Content -LiteralPath $af -Raw | ConvertFrom-Json
        $kv.cleanup = $a.cleanup.status; $kv.abnormal = ($a.cleanup.abnormalExits -join ' | '); $kv.safety = $a.outputSafety.status
        $kv.quarantined = ($a.outputSafety.quarantined -join ' '); $kv.steps = (($a.steps | ForEach-Object name) -join ','); $kv.interrupted = $a.interrupted
        $kv.warnings = ($a.warnings -join ' | '); $kv.testsVerdict = $a.tests.verdict; $kv.fixturesReady = $a.fixtures.ready
        $kv.sftp = $a.fixtures.sftpContainer; $kv.browserImage = $a.images.browser.localImageId; $kv.honesty = $a.honesty.verdict
        $kv.packageCache = $a.packageCache
        $kv.workingState = $a.source.workingStateSha256; $kv.sourceAfter = $a.source.after.commit
    }
}
if ($VerdictOut -and (Test-Path -LiteralPath $VerdictOut) -and -not $bad.Count) {
    $o = Get-Content -LiteralPath $VerdictOut -Raw | ConvertFrom-Json; $kv.outExitCode = $o.exitCode; $kv.outVerdict = $o.verdict
}
$kv.GetEnumerator() | ForEach-Object { '{0}={1}' -f $_.Key, (($_.Value -as [string]) -replace '[\r\n]', ' ') } | Set-Content -LiteralPath $OutKv
PS1
}

write_apt_stubs() { # stand-ins for apt-get, apt-cache and dpkg-query, for the install-locked.sh unit cases
    local b=$WORK/aptstub/bin
    mkdir -p "$b"
    cat > "$b/apt-get" <<'STUB'
#!/usr/bin/env bash
# apt-get stand-in: names list files from the given sources the way apt does; installs by appending to $STUB_DPKG.
set -euo pipefail
parts=''; args=()
sc() { sed -n "s/^$1=//p" "$STUB_SCENARIO" | tail -n 1; }
while [ $# -gt 0 ]; do
    case "$1" in
        -o) case "$2" in Dir::Etc::SourceParts=*) parts=${2#*=} ;; esac; shift 2 ;;
        -y|-q|--no-install-recommends) shift ;;
        *) args+=("$1"); shift ;;
    esac
done
lists=$APT_ROOT/var/lib/apt/lists
case "${args[0]}" in
    update)
        [ -n "$parts" ] || { echo "stub: update would read the image's own sources" >&2; exit 100; }
        mkdir -p "$lists/partial"; : > "$lists/lock"
        for f in "$parts"/*.sources; do
            for u in $(sed -n 's/^URIs: *//p' "$f"); do
                base=$(printf '%s' "$u" | sed -E 's#^[a-z]+://##; s#/+$##; s#/#_#g')
                [ -z "$(sc rename_snapshot)" ] || base=$(printf '%s' "$base" | sed -E "s/[0-9]{8}T[0-9]{6}Z/$(sc rename_snapshot)/")
                for s in $(sed -n 's/^Suites: *//p' "$f"); do
                    printf 'Origin: Ubuntu\nDate: %s\n' "$(sc inrelease_date)" > "$lists/${base}_dists_${s}_InRelease"
                    : > "$lists/${base}_dists_${s}_main_binary-amd64_Packages.lz4"
                done
            done
        done
        [ -z "$(sc extra_list)" ] || : > "$lists/$(sc extra_list)" ;;
    install)
        for p in "${args[@]:1}"; do echo "$p" >> "$STUB_DPKG"; done
        [ -z "$(sc install_extra)" ] || sc install_extra >> "$STUB_DPKG"
        if [ -n "$(sc install_change)" ]; then sed -i "s/^$(sc install_change | cut -d= -f1)=.*/$(sc install_change)/" "$STUB_DPKG"; fi ;;
    *) echo "stub: unsupported apt-get ${args[0]}" >&2; exit 100 ;;
esac
STUB
    printf '#!/usr/bin/env bash\ncat "$STUB_DPKG"\n' > "$b/dpkg-query"
    printf '#!/usr/bin/env bash\nfor a in "$@"; do case "$a" in -o|Dir::*|policy) ;; *) printf "%%s:\\n  500 stub\\n" "$a" ;; esac; done\n' > "$b/apt-cache"
    chmod +x "$b"/*
}

# ---- case helpers --------------------------------------------------------------------------------------------------
bad() { CASE_OK=false; CASE_MSG+=("$*"); }
begin() { # <case function>
    C=$WORK/cases/${1#case_}
    rm -rf "$C"; mkdir -p "$C/docker"
    export FAKE_DOCKER_STATE=$C/docker APPERTURE_RUNNER_HOME=$C/home
    : > "$C/docker/scenario"
    SRC=$C/src; git clone -q "$WORK/template" "$SRC"
    COMMIT=$(git -C "$SRC" rev-parse HEAD); TREE=$(git -C "$SRC" rev-parse 'HEAD^{tree}')
    RUNNER=$R/runner.sh; RID=${1#case_}; RID=${RID//_/-}; RID=${RID:0:32}; RUNS=0; CASE_OK=true; CASE_MSG=(); K=()
}
scen() { printf '%s\n' "$@" >> "$FAKE_DOCKER_STATE/scenario"; }
attempt_count() { local a=("$APPERTURE_RUNNER_HOME/runs/$RID"/attempts/*/); printf '%s' "${#a[@]}"; }
records() { # <attempts-before> <attempts-after>
    local k v rundir=''
    K=()
    [ -z "$RID" ] || rundir=$APPERTURE_RUNNER_HOME/runs/$RID
    if ! pwsh -NoProfile -NonInteractive -File "$WORK/records.ps1" -RunDir "$rundir" -VerdictOut "$C/verdict-out.json" \
            -OutKv "$C/records.kv" > "$C/records.log" 2>&1; then
        bad "records check failed: $(tail -n 2 "$C/records.log" | tr '\n' ' ')"; return
    fi
    while IFS='=' read -r k v; do K[$k]=$v; done < "$C/records.kv"
    [ -z "${K[jsonBad]:-}" ] || bad "invalid JSON: ${K[jsonBad]}"
    if [ "$2" -gt "$1" ] && [ "${K[exitCode]:-}" != "$RC" ]; then bad "exit $RC but verdict.json says '${K[exitCode]:-none}'"; fi
    if [ -f "$C/verdict-out.json" ] && [ "${K[outExitCode]:-}" != "$RC" ]; then bad "exit $RC but --verdict-out says '${K[outExitCode]:-none}'"; fi
}
run() { # <runner arguments...>: run in the foreground, then check the records
    local before
    RUNS=$(( RUNS + 1 )); OUT=$C/out.$RUNS.txt; rm -f "$C/verdict-out.json"
    before=$(attempt_count)
    timeout -k 10 300 "$RUNNER" "$@" > "$OUT" 2>&1; RC=$?
    records "$before" "$(attempt_count)"
}
run_bg() { # <runner arguments...>: start in the background with SIGINT at its default (bash ignores it for '&' jobs)
    RUNS=$(( RUNS + 1 )); OUT=$C/out.$RUNS.txt; rm -f "$C/verdict-out.json"
    BEFORE=$(attempt_count)
    env --default-signal=INT "$RUNNER" "$@" > "$OUT" 2>&1 &
    PID=$!
}
finish_bg() {
    local i
    for (( i = 0; i < 600; i++ )); do kill -0 "$PID" 2> /dev/null || break; sleep 0.1; done
    if kill -0 "$PID" 2> /dev/null; then kill -KILL "$PID"; bad "the runner did not exit within 60 s"; fi
    wait "$PID"; RC=$?
    records "$BEFORE" "$(attempt_count)"
}
wait_for() { # <marker> [seconds]
    local i
    for (( i = 0; i < ${2:-60} * 10; i++ )); do [ -e "$FAKE_DOCKER_STATE/marker.$1" ] && return 0; sleep 0.1; done
    bad "marker $1 never appeared"; return 1
}
# Output channels that go away. None of them may change the result, finalize an attempt twice or hide an evidence failure.
run_pty() { # <runner arguments...>: start on a real pseudo-terminal (util-linux script) in the background
    RUNS=$(( RUNS + 1 )); OUT=$C/out.$RUNS.txt; rm -f "$C/verdict-out.json" "$C/rc"
    BEFORE=$(attempt_count)
    # The session leader stands in for an interactive shell: on hang-up it sends SIGHUP to its job, as bash does, and
    # keeps the job's exit status. The runner writes to the terminal; after the hang-up every such write fails (EIO).
    cat > "$C/session.sh" <<'SH'
rc_file=$1; shift
"$@" & job=$!
trap 'kill -HUP "$job" 2> /dev/null' HUP
while :; do wait "$job"; rc=$?; [ "$rc" -gt 128 ] && kill -0 "$job" 2> /dev/null && continue; break; done
echo "$rc" > "$rc_file"
SH
    SHELL=/bin/bash script -q -f -c "$(printf '%q ' bash "$C/session.sh" "$C/rc" "$RUNNER" "$@")" "$OUT" < /dev/null > /dev/null 2>&1 &
    PID=$!
}
hang_up() { kill -KILL "$PID"; wait "$PID" 2> /dev/null; } # the terminal goes away: the master side of the pty closes
finish_pty() {
    local i
    for (( i = 0; i < 600; i++ )); do [ -s "$C/rc" ] && break; sleep 0.1; done
    if [ -s "$C/rc" ]; then RC=$(cat "$C/rc"); else RC=none; bad "the runner did not exit within 60 s of the hang-up"; fi
    records "$BEFORE" "$(attempt_count)"
}
run_pipe() { # <stop-text> <runner arguments...>: stdout and stderr go into a pipe whose reader leaves after the first line
             # containing <stop-text>. With PIPE_IGNORED=1 the runner starts with SIGPIPE ignored, so writes fail with EPIPE.
    local stop=$1 before pre=(); shift
    RUNS=$(( RUNS + 1 )); OUT=$C/out.$RUNS.txt; rm -f "$C/verdict-out.json" "$C/rc"
    before=$(attempt_count)
    [ "${PIPE_IGNORED:-0}" = 0 ] || pre=(env --ignore-signal=PIPE)
    # The reader is a read loop, which takes one line at a time (awk may wait for a full buffer and outlive the writer).
    { timeout -k 10 300 "${pre[@]}" "$RUNNER" "$@" 2>&1; echo "$?" > "$C/rc"; } \
        | while IFS= read -r line; do printf '%s\n' "$line"; [[ $line != *"$stop"* ]] || break; done > "$OUT"
    RC=$(cat "$C/rc" 2> /dev/null || echo none)
    records "$before" "$(attempt_count)"
}
run_closed() { # [--stdout-only] <runner arguments...>: standard output and standard error fail on every write (/dev/full);
               # with --stdout-only, standard error goes to the case's terminal-output file instead
    local before only=false
    if [ "${1:-}" = --stdout-only ]; then only=true; shift; fi
    RUNS=$(( RUNS + 1 )); OUT=$C/out.$RUNS.txt; rm -f "$C/verdict-out.json"; : > "$OUT"
    before=$(attempt_count)
    if [ "$only" = true ]; then timeout -k 10 300 "$RUNNER" "$@" > /dev/full 2> "$OUT"; RC=$?
    else timeout -k 10 300 "$RUNNER" "$@" > /dev/full 2>&1; RC=$?; fi
    records "$before" "$(attempt_count)"
}
ledger_lines() { local f=$APPERTURE_RUNNER_HOME/runs/$RID/attempts.jsonl; if [ -f "$f" ]; then wc -l < "$f"; else echo 0; fi; }
teardown_passes() {
    local f=$FAKE_DOCKER_STATE/calls.log
    if [ -f "$f" ]; then grep -c -- "^ps -a --filter label=io.apperture.runner.run=$RID " "$f" || true; else echo 0; fi
}
finalized_once() { # <ledger-lines-before> <listings-before>: the last runner call finalized one attempt exactly once
    local l t
    l=$(ledger_lines); t=$(teardown_passes)
    [ "$l" -eq $(( $1 + 1 )) ] || bad "attempts.jsonl has $l line(s), expected $(( $1 + 1 ))"
    # Each call lists the run's containers once before it starts (leftovers) and once per teardown pass.
    [ "$t" -eq $(( $2 + 2 )) ] || bad "$(( t - $2 - 1 )) teardown pass(es), expected 1"
}
local_run() { run local --run "$RID" --checkout "$SRC" "${FOCUS[@]}" --verdict-out "$C/verdict-out.json" "$@"; }
verify_run() { run verify --run "$RID" --checkout "$SRC" --commit "$COMMIT" --tree "$TREE" --suite solution --verdict-out "$C/verdict-out.json" "$@"; }
rc_is() { [ "$RC" = "$1" ] || bad "exit $RC, expected $1: $(grep -E 'REFUSED|reason|verdict' "$OUT" | tail -n 4 | tr '\n' ' ')"; }
kv_is() { [ "${K[$1]:-}" = "$2" ] || bad "$1 is '${K[$1]:-}', expected '$2'"; }
kv_has() { [[ ${K[$1]:-} == *"$2"* ]] || bad "$1 '${K[$1]:-}' lacks '$2'"; }
kv_lacks() { [[ ${K[$1]:-} != *"$2"* ]] || bad "$1 '${K[$1]:-}' contains '$2'"; }
out_has() { grep -qF -- "$1" "$OUT" || bad "terminal output lacks '$1'"; }
out_lacks() { ! grep -qF -- "$1" "$OUT" || bad "terminal output contains '$1'"; }
calls_have() { grep -qE -- "$1" "$FAKE_DOCKER_STATE/calls.log" || bad "docker was never called with /$1/"; }
calls_lack() { ! grep -qE -- "$1" "$FAKE_DOCKER_STATE/calls.log" || bad "docker was called with /$1/"; }
left() { # this run's containers and networks still in the fake engine
    local d
    for d in "$FAKE_DOCKER_STATE"/containers/*/ "$FAKE_DOCKER_STATE"/networks/*/; do
        if grep -qx "io.apperture.runner.run=$RID" "$d/labels" 2> /dev/null; then basename "$d"; fi
    done
}
no_caches_left() { # the run keeps its results and nothing it downloaded or generated
    local d=$APPERTURE_RUNNER_HOME/runs/$RID
    [ ! -e "$d/home" ] && [ ! -e "$d/nuget" ] && [ ! -e "$d/nuget-scratch" ] || bad "caches of the run remain: $(cd "$d" && echo *)"
    [ -f "$d/attempts/1/evidence/verdict.json" ] && [ -d "$d/attempts/1/logs" ] && [ -f "$d/attempts.jsonl" ] || bad "results of the run are gone"
}
none_left() { local l; l=$(left | tr '\n' ' '); [ -z "$l" ] || bad "resources left: $l"; }
fake_container() { # <name> <running> <network> <label>...
    local d=$FAKE_DOCKER_STATE/containers/$1
    mkdir -p "$d"; echo "$2" > "$d/running"; echo 0 > "$d/exit"; echo false > "$d/oom"; printf '%s' "$3" > "$d/network"
    shift 3; printf '%s\n' "$@" > "$d/labels"
}
fake_network() { # <name> <label>...
    local d=$FAKE_DOCKER_STATE/networks/$1
    mkdir -p "$d"; : > "$d/attached"; shift; printf '%s\n' "$@" > "$d/labels"
}
secret_in_quarantine() { # <regex>: first match inside this run's quarantined files
    grep -rhoE -- "$1" "$APPERTURE_RUNNER_HOME/runs/$RID"/attempts/*/quarantine 2> /dev/null | head -n 1
}
nowhere_but_quarantine() { # <value>: absent from the terminal, from every file and folder name (quarantine/ included),
                            # and from the content of every runner file and exported verdict outside quarantine/
    local hits
    [ -n "$1" ] || { bad "no secret value to look for"; return; }
    ! grep -qF -- "$1" "$C"/out.*.txt || bad "a secret reached the terminal"
    hits=$(grep -rlF --exclude-dir=quarantine -- "$1" "$APPERTURE_RUNNER_HOME" "$C"/verdict-out.json 2> /dev/null | tr '\n' ' ')
    [ -z "$hits" ] || bad "a secret is in: $hits"
    hits=$(find "$APPERTURE_RUNNER_HOME" -name "*$1*" 2> /dev/null | tr '\n' ' ')
    [ -z "$hits" ] || bad "a secret is in a name: $hits"
}
canary_given() { cat "$FAKE_DOCKER_STATE/canary.last" 2> /dev/null; } # the canary the fake engine last saw
sums_hold() { # <attempt>: SHA256SUMS covers exactly the retained files of the attempt
    local adir=$APPERTURE_RUNNER_HOME/runs/$RID/attempts/$1
    (cd "$adir" && sha256sum -c --quiet --strict evidence/SHA256SUMS > /dev/null 2>&1) || bad "attempt $1: SHA256SUMS does not match the files present"
    # The evidence check writes check.kv and its log after the sums it checks, so this comparison leaves both out.
    [ "$(cd "$adir" && find evidence logs results -type f ! -name SHA256SUMS ! -path evidence/check.kv ! -path logs/evidence-check.log | LC_ALL=C sort)" \
        = "$(awk '$2 != "evidence/check.kv" && $2 != "logs/evidence-check.log" { print $2 }' "$adir/evidence/SHA256SUMS" | LC_ALL=C sort)" ] \
        || bad "attempt $1: SHA256SUMS does not list exactly the retained files"
}
runner_copy() { # <sed expression for runner.conf>: use a modified copy of the runner for this case
    rm -rf "$C/runner"; cp -r "$R" "$C/runner"; sed -i "$1" "$C/runner/runner.conf"; RUNNER=$C/runner/runner.sh
}

# ---- arguments and refusals ----------------------------------------------------------------------------------------
case_a01_usage() {
    run; rc_is 2; out_has 'runner.sh local'
    RUNNER=$R/runner.sh; run --help; rc_is 0; out_has 'Exit codes'
}
case_a02_unknown_command() { run bogus --run x; rc_is 2; out_has "unknown command 'bogus'"; }
case_a03_bad_run_ids() {
    local id
    for id in Bad_ID a--b -a 'a b' '' "$(printf 'a%.0s' {1..33})"; do
        run local --run "$id" --checkout "$SRC" "${FOCUS[@]}" --verdict-out "$C/verdict-out.json"; rc_is 2; kv_is outVerdict refused
    done
    [ ! -d "$APPERTURE_RUNNER_HOME/runs" ] || [ -z "$(ls -A "$APPERTURE_RUNNER_HOME/runs")" ] || bad "a refused run created a workspace"
}
case_a04_empty_filter() {
    run local --run "$RID" --checkout "$SRC" --project tests/Sample.Tests/Sample.Tests.csproj --filter '' --verdict-out "$C/verdict-out.json"
    rc_is 2; out_has 'filter is empty'
    run local --run "$RID" --checkout "$SRC" --project tests/Sample.Tests/Sample.Tests.csproj --filter '   ' --verdict-out "$C/verdict-out.json"
    rc_is 2
}
case_a05_filter_needs_project() { run local --run "$RID" --checkout "$SRC" --filter 'FullyQualifiedName~X'; rc_is 2; out_has 'project is required'; }
case_a06_project_outside() {
    run local --run "$RID" --checkout "$SRC" --project ../x.csproj --filter X; rc_is 2
    run local --run "$RID" --checkout "$SRC" --project tests/Missing/Missing.csproj --filter X; rc_is 2
}
case_a07_options_per_command() {
    scen test_trx=pass.trx
    local_run --commit "$COMMIT"; rc_is 2; out_has 'not an option of local'
    verify_run --configuration Debug; rc_is 2
    verify_run --filter X; rc_is 2
    local_run; rc_is 0
    run rerun --run "$RID" --fixtures; rc_is 2; out_has 'not an option of rerun'
    run teardown --run "$RID" --checkout "$SRC"; rc_is 2
}
case_a08_default_checkout_outside_git() { run local --run "$RID" "${FOCUS[@]}"; rc_is 2; out_has 'not a git working tree'; }
case_a09_engine_down() { scen engine=down; local_run; rc_is 2; out_has 'not reachable'; }
case_a10_nothing_to_do() { run local --run "$RID" --checkout "$SRC"; rc_is 2; out_has 'nothing to do'; }

# ---- collisions and isolation --------------------------------------------------------------------------------------
case_b01_collision_directory() { scen test_trx=pass.trx; local_run; rc_is 0; local_run; rc_is 2; out_has 'already exists'; }
case_b02_collision_name() {
    fake_container "apperture-runner-$RID--stray" false '' owner=someone
    local_run; rc_is 2; out_has 'already exist'
}
case_b03_collision_label() {
    fake_container unrelated-name false '' "io.apperture.runner.run=$RID"
    local_run; rc_is 2; out_has 'already exist'
}
case_b04_listing_fails() { scen list_fail=1; local_run; rc_is 2; out_has 'cannot list Docker resources'; }
case_b05_lock() {
    scen test_trx=pass.trx
    local_run; rc_is 0
    flock -n "$APPERTURE_RUNNER_HOME/runs/$RID/lock" sleep 4 & local holder=$!
    sleep 0.5
    run rerun --run "$RID"; rc_is 2; out_has 'in use'
    run teardown --run "$RID"; rc_is 2
    wait "$holder"
    run rerun --run "$RID" --no-build; rc_is 0
}
case_b06_other_run_untouched() {
    fake_network apperture-runner-other--net io.apperture.runner.run=other
    fake_container apperture-runner-other--sql true apperture-runner-other--net io.apperture.runner.run=other io.apperture.runner.role=sql
    echo apperture-runner-other--sql > "$FAKE_DOCKER_STATE/networks/apperture-runner-other--net/attached"
    scen test_trx=pass.trx
    local_run --fixtures; rc_is 0; kv_is fixturesReady True; none_left
    run teardown --run "$RID"; rc_is 0; out_has "nothing of run $RID"
    calls_lack '^(stop|rm|network rm) .*apperture-runner-other--'
    [ -d "$FAKE_DOCKER_STATE/containers/apperture-runner-other--sql" ] && [ -d "$FAKE_DOCKER_STATE/networks/apperture-runner-other--net" ] \
        || bad "the other run's resources are gone"
}
case_b07_teardown_label_without_prefix() {
    fake_container intruder true '' "io.apperture.runner.run=$RID"
    run teardown --run "$RID"; rc_is 3; out_has 'left alone'
    calls_lack '^(stop|rm) .*intruder'
}

# ---- outcomes ------------------------------------------------------------------------------------------------------
case_c01_focused_pass() {
    scen test_trx=pass.trx
    local_run; rc_is 0; kv_is verdict pass; kv_is mode local-iteration; kv_is evidence False; kv_is cleanup complete
    kv_has steps image-build,probe-runner,build-Sample.Tests,test; kv_is testsVerdict pass; out_has 'LOCAL ITERATION'; none_left
    [ -n "${K[runnerImageId]:-}" ] || bad "no runner image ID recorded"
    calls_have '^run .*--network none .*Get-RunnerResult\.ps1 -Trx'
    calls_lack 'docker\.sock'
}
case_c02_zero_executed() { scen test_trx=zero.trx test_rc=1; local_run; rc_is 1; kv_has reasons zero-executed; }
case_c03_all_skipped() { scen test_trx=skipped.trx test_rc=1; local_run; rc_is 1; kv_has reasons zero-executed; }
case_c04_failing_child() {
    scen test_trx=fail.trx test_rc=1
    local_run; rc_is 1; kv_has reasons tests-failed; out_has 'last lines of logs/test.log'; kv_is cleanup complete
}
case_c05_no_trx_exit_0() { local_run; rc_is 3; kv_has reasons evidence-incomplete; kv_is testsVerdict no-results; }
case_c06_pass_trx_nonzero_exit() { scen test_trx=pass.trx test_rc=1; local_run; rc_is 1; kv_has reasons test-run-failed; }
case_c07_exit_125() { scen build_rc=125; local_run; rc_is 3; kv_has reasons build-not-run; kv_lacks steps test; }
case_c08_timeout_124() { scen test_rc=124; local_run; rc_is 3; kv_has reasons test-timeout; }
case_c09_killed_137() { scen test_trx=pass.trx test_rc=137; local_run; rc_is 3; kv_has reasons test-killed; }
case_c10_image_build_failed() { scen image_build_rc=1; local_run; rc_is 3; kv_has reasons image-build-failed; kv_lacks steps test; none_left; }
case_c11_image_stale_label() { scen build_label=stale; local_run; rc_is 3; kv_has reasons image-stale; kv_lacks steps test; }
case_c12_image_no_id() { scen build_no_iid=1; local_run; rc_is 3; kv_has reasons 'no image ID'; }
case_c13_image_package_mismatch() {
    scen probe_pkg_name=libpng16-16t64 probe_pkg_version=1.6.43-5ubuntu0.1
    local_run; rc_is 3; kv_has reasons image-stale; kv_lacks steps test
}
case_c14_rerun_attempts_separate() {
    scen test_trx=pass.trx
    local_run; rc_is 0
    : > "$FAKE_DOCKER_STATE/scenario"; scen test_trx=fail.trx test_rc=1
    run rerun --run "$RID" --no-build --verdict-out "$C/verdict-out.json"; rc_is 1; kv_is attempt 2; kv_lacks steps build-
    [ "$(wc -l < "$APPERTURE_RUNNER_HOME/runs/$RID/attempts.jsonl")" = 2 ] || bad "attempts.jsonl should have 2 lines"
    grep -q '"exitCode":0' "$APPERTURE_RUNNER_HOME/runs/$RID/attempts/1/evidence/verdict.json" || bad "attempt 1 lost its pass"
}
case_c19_local_runs_share_packages() {
    local first=$RID shared=$APPERTURE_RUNNER_HOME/packages
    scen test_trx=pass.trx
    local_run; rc_is 0; kv_is packageCache shared
    RID=second-run; local_run; rc_is 0; kv_is packageCache shared
    [ -d "$shared/nuget/sample.package" ] || bad "no package in the shared folder"
    [ ! -e "$APPERTURE_RUNNER_HOME/runs/$first/nuget" ] && [ ! -e "$APPERTURE_RUNNER_HOME/runs/$RID/nuget" ] || bad "a local run made its own package folder"
    calls_have "$shared/nuget:/nuget .*$shared/scratch:/nuget-scratch .*NUGET_SCRATCH=/nuget-scratch .*NUGET_HTTP_CACHE_PATH=/tmp/"
    run teardown --run "$RID"; rc_is 0; out_has 'nothing of run'
    [ -d "$shared/nuget/sample.package" ] || bad "teardown removed the shared packages"
}
case_c20_teardown_removes_old_caches() {
    scen test_trx=pass.trx
    local_run; rc_is 0
    mkdir -p "$APPERTURE_RUNNER_HOME/runs/$RID/nuget/old.package" "$APPERTURE_RUNNER_HOME/runs/$RID/home/.local"
    run teardown --run "$RID"; rc_is 0; out_has 'nuget folder removed'; no_caches_left
}
case_c21_no_build_needs_packages() {
    local d=$APPERTURE_RUNNER_HOME/runs/$RID
    scen test_trx=pass.trx
    local_run; rc_is 0
    mkdir -p "$d/nuget/old.package"                      # a run built before local runs shared packages
    run rerun --run "$RID" --no-build; rc_is 2; out_has 'without --no-build'
    [ -d "$d/nuget/old.package" ] || bad "a refused rerun removed the packages"
    run rerun --run "$RID"; rc_is 0; no_caches_left
    rm -rf "$APPERTURE_RUNNER_HOME/packages"
    run rerun --run "$RID" --no-build; rc_is 2; out_has 'without --no-build'
}
case_c22_failed_run_cleans_up() {
    local other=$APPERTURE_RUNNER_HOME/runs/other
    mkdir -p "$other/home" "$other/nuget" "$other/attempts"
    scen test_trx=fail.trx test_rc=1
    local_run; rc_is 1; no_caches_left
    : > "$FAKE_DOCKER_STATE/scenario"; scen build_rc=1
    RID=broken-build; local_run; rc_is 1; no_caches_left
    [ -d "$other/home" ] && [ -d "$other/nuget" ] && [ -d "$other/attempts" ] || bad "another run was touched"
}
case_c23_cache_removal_fails() {
    scen test_trx=pass.trx build_lock_home=1
    local_run; rc_is 0; kv_is cleanup complete; kv_has warnings 'could not remove home'; out_has 'could not remove home'
    chmod 700 "$APPERTURE_RUNNER_HOME/runs/$RID/home/cache"
    run teardown --run "$RID"; rc_is 0; no_caches_left
}
case_c15_rerun_of_verification_refused() {
    scen test_trx='pass.trx browser.trx'
    verify_run; rc_is 0
    run rerun --run "$RID"; rc_is 2; out_has 'verification run'
}
case_c16_honesty_local() {
    run local --run "$RID" --checkout "$SRC" --honesty --verdict-out "$C/verdict-out.json"
    rc_is 0; kv_is honesty PASS; kv_has steps build-Apperture.IntegrationTests,honesty
}
case_c17_honesty_fails() {
    scen honesty_verdict=FAIL honesty_rc=1
    run local --run "$RID" --checkout "$SRC" --honesty --verdict-out "$C/verdict-out.json"; rc_is 1; kv_has reasons honesty-failed
}
case_c18_honesty_no_report() {
    scen honesty_report=none
    run local --run "$RID" --checkout "$SRC" --honesty --verdict-out "$C/verdict-out.json"; rc_is 3; kv_has reasons evidence-incomplete
}

# ---- verification --------------------------------------------------------------------------------------------------
case_d01_verify_wrong_commit() {
    run verify --run "$RID" --checkout "$SRC" --commit "$(printf '%040d' 1)" --tree "$TREE" --suite solution --verdict-out "$C/verdict-out.json"
    rc_is 2; out_has 'HEAD is'; kv_is outVerdict refused; calls_lack '^build'
}
case_d02_verify_wrong_tree() {
    run verify --run "$RID" --checkout "$SRC" --commit "$COMMIT" --tree "$(printf '%040d' 2)" --suite solution; rc_is 2; out_has 'tree is'
}
case_d03_verify_dirty_tracked() {
    local before status
    echo "local edit" >> "$SRC/README.md"
    before=$(sha256sum < "$SRC/README.md"); status=$(git -C "$SRC" status --porcelain)
    verify_run; rc_is 2; out_has 'tracked file(s) changed'
    [ "$(sha256sum < "$SRC/README.md")" = "$before" ] || bad "the runner changed the developer's file"
    [ "$(git -C "$SRC" status --porcelain)" = "$status" ] || bad "the checkout's state changed"
    [ -z "$(git -C "$SRC" stash list)" ] || bad "something was stashed"
}
case_d04_verify_untracked() { echo x > "$SRC/new.txt"; verify_run; rc_is 2; out_has 'untracked'; [ -f "$SRC/new.txt" ] || bad "untracked file removed"; }
case_d05_verify_pass() {
    scen test_trx='pass.trx browser.trx'
    verify_run; rc_is 0; kv_is verdict pass; kv_is mode verification; kv_is evidence True; kv_is fixturesReady True
    kv_has steps restore,build,honesty,test; kv_is sourceAfter "$COMMIT"; kv_is cleanup complete; none_left
    out_has 'VERIFICATION'
}
case_d15_verify_owns_its_packages() {
    mkdir -p "$APPERTURE_RUNNER_HOME/packages/nuget/planted.package"
    scen test_trx='pass.trx browser.trx'
    verify_run; rc_is 0; kv_is packageCache run-owned; kv_is cleanup complete
    calls_have "runs/$RID/nuget:/nuget .*runs/$RID/nuget-scratch:/nuget-scratch"
    calls_lack "$APPERTURE_RUNNER_HOME/packages/"
    no_caches_left
    [ -d "$APPERTURE_RUNNER_HOME/packages/nuget/planted.package" ] || bad "the shared packages were removed"
}
case_d16_verify_interrupted_removes_packages() {
    scen test_hang=1
    run_bg verify --run "$RID" --checkout "$SRC" --commit "$COMMIT" --tree "$TREE" --suite solution --verdict-out "$C/verdict-out.json"
    wait_for test && kill -TERM "$PID"
    finish_bg; rc_is 143; kv_is cleanup complete; none_left
    no_caches_left
}
case_d06_verify_missing_assembly() {
    scen test_trx=pass.trx
    verify_run; rc_is 3; kv_is testsVerdict incomplete; kv_has reasons 'Apperture.BrowserTests'
}
case_d07_verify_lowercase_codebase() { scen test_trx='pass.trx browser-lowercase.trx'; verify_run; rc_is 0; }
case_d08_verify_tree_changed_during_run() {
    scen test_trx='pass.trx browser.trx' test_touch=README.md
    verify_run; rc_is 1; kv_has reasons source-changed-during-run
}
case_d09_verify_worktree() {
    git -C "$SRC" worktree add -q "$C/wt" 2> /dev/null
    run verify --run "$RID" --checkout "$C/wt" --commit "$COMMIT" --tree "$TREE" --suite solution; rc_is 2; out_has 'not a folder'
}
case_d10_verify_ignored_input() { echo 'X=1' > "$SRC/.env"; verify_run; rc_is 2; out_has 'ignored files'; }
case_d12_verify_hidden_skip_worktree() { # an edit hidden from git status must not reach a verification
    git -C "$SRC" update-index --skip-worktree README.md; echo "hidden edit" >> "$SRC/README.md"
    verify_run; rc_is 2; out_has "hidden from git status"
}
case_d13_verify_untracked_appears_during_run() {
    scen test_trx='pass.trx browser.trx' test_create=Extra.cs
    verify_run; rc_is 1; kv_has reasons source-changed-during-run
}
case_d14_verify_build_output_present() { # bin/ and obj/ from earlier builds must not feed a verification
    echo "bin/" >> "$SRC/.git/info/exclude"; mkdir -p "$SRC/bin"; echo stale > "$SRC/bin/stale.dll"
    verify_run; rc_is 2; out_has "ignored files"
}
case_d11_verify_browser() {
    scen test_trx=browser.trx
    verify_run --suite browser; rc_is 0; kv_is fixturesReady True; kv_is sftp ''
    [ -n "${K[browserImage]:-}" ] || bad "no browser image ID recorded"
    calls_lack '^run .*role=sftp'
}

# ---- fixtures ------------------------------------------------------------------------------------------------------
case_e01_fixture_config_missing() {
    runner_copy "s/^SQL_IMAGE=.*/SQL_IMAGE=''/"
    local_run --fixtures; rc_is 2; out_has 'fixture-config-missing'
    verify_run; rc_is 2
}
case_e02_playwright_mismatch() {
    sed -i 's/Include="Microsoft.Playwright" Version="[^"]*"/Include="Microsoft.Playwright" Version="1.0.0"/' "$SRC/Directory.Packages.props"
    run local --run "$RID" --checkout "$SRC" --browser --filter 'FullyQualifiedName~HarnessSmokeTests'; rc_is 2; out_has 'Microsoft.Playwright'
}
case_e03_sftp_down() { scen sftp=down; local_run --fixtures; rc_is 3; kv_has reasons sftp-not-ready; kv_lacks steps test; kv_is cleanup complete; none_left; }
case_e04_sql_wrong_identity() { scen sql_identity=wrong; local_run --fixtures; rc_is 3; kv_has reasons sql-identity; none_left; }
case_e05_published_port() { scen 'ports_sql=1433/tcp -> 0.0.0.0:14330'; local_run --fixtures; rc_is 3; kv_has reasons fixture-unsafe; none_left; }
case_e06_mounts() { scen mounts_sftp=1; local_run --fixtures; rc_is 3; kv_has reasons fixture-unsafe; }
case_e07_sql_never_ready() {
    runner_copy "s/^SQL_READY_SECONDS=.*/SQL_READY_SECONDS='4'/"
    scen sql_ready=never; local_run --fixtures; rc_is 3; kv_has reasons sql-not-ready; none_left
}
case_e08_pull_by_digest() {
    scen pull_needed=1 test_trx=pass.trx
    local_run --fixtures; rc_is 0; calls_have '^pull mcr\.microsoft\.com/mssql/server@sha256:'; calls_have '^pull atmoz/sftp@sha256:'
}
case_e09_sql_start_fails() { scen sql_start_fail=1; local_run --fixtures; rc_is 3; kv_has reasons sql-start-failed; none_left; }

# ---- output safety -------------------------------------------------------------------------------------------------
case_f01_canary_in_log() {
    local canary
    scen test_trx=pass.trx test_echo=canary
    local_run; rc_is 1; kv_is safety leak; kv_has quarantined logs/test.log; out_lacks 'last lines of'
    canary=$(secret_in_quarantine 'ARC[A-Za-z0-9]{29}'); nowhere_but_quarantine "$canary"
}
case_f02_password_in_log() {
    local pw
    scen test_trx=pass.trx test_echo=password
    local_run --fixtures; rc_is 1; kv_is safety leak; kv_has reasons output-safety
    pw=$(secret_in_quarantine 'PASSWORD-ECHO [A-Za-z0-9]+' | cut -d' ' -f2); nowhere_but_quarantine "$pw"
}
case_f03_canary_in_results() {
    local canary
    scen test_trx=pass.trx test_write=canary
    local_run; rc_is 1; kv_has quarantined results/test/stray-output.txt
    canary=$(secret_in_quarantine 'ARC[A-Za-z0-9]{29}'); nowhere_but_quarantine "$canary"
}
case_f04_secret_in_a_reason() {
    local pw
    scen sql_identity=password
    local_run --fixtures; rc_is 3; kv_has reasons sql-identity
    pw=$(grep -rhoE 'Q[A-Za-z0-9]{12}k7[A-Za-z0-9]{13}' "$FAKE_DOCKER_STATE/calls.log" "$APPERTURE_RUNNER_HOME" "$C"/out.*.txt 2> /dev/null | head -n 1)
    if [ -n "$pw" ]; then bad "a run password is visible outside the fake engine's state"; fi
}

# ---- interruption --------------------------------------------------------------------------------------------------
case_g01_sigterm_during_setup() {
    scen sql_ready=never exec_sleep=1
    run_bg local --run "$RID" --checkout "$SRC" "${FOCUS[@]}" --fixtures --verdict-out "$C/verdict-out.json"
    wait_for exec && kill -TERM "$PID"
    finish_bg; rc_is 143; kv_is verdict interrupted; kv_is interrupted TERM; kv_is cleanup complete; none_left
    ! compgen -G "$APPERTURE_RUNNER_HOME/runs/$RID/state/*.env" > /dev/null || bad "credential files remain"
    run teardown --run "$RID"; rc_is 0; out_has "nothing of run $RID"
}
case_g02_sigint_during_test() {
    scen test_hang=1
    run_bg local --run "$RID" --checkout "$SRC" "${FOCUS[@]}" --fixtures --verdict-out "$C/verdict-out.json"
    wait_for test && kill -INT "$PID"
    finish_bg; rc_is 130; kv_is verdict interrupted; kv_is interrupted INT; kv_is cleanup complete; none_left; no_caches_left
}

case_g03_sighup_during_test() { # a closed terminal or session must not leave a pass in the records
    scen test_hang=1
    run_bg local --run "$RID" --checkout "$SRC" "${FOCUS[@]}" --fixtures --verdict-out "$C/verdict-out.json"
    wait_for test && kill -HUP "$PID"
    finish_bg; rc_is 129; kv_is verdict interrupted; kv_is interrupted HUP; kv_is cleanup complete; none_left
}

# ---- cleanup failures ----------------------------------------------------------------------------------------------
case_g04_late_output_scanned() { # output written while the step is being stopped is scanned too
    local canary
    scen test_hang=1 test_term_echo=canary
    run_bg local --run "$RID" --checkout "$SRC" "${FOCUS[@]}"
    wait_for test && kill -INT "$PID"
    finish_bg; rc_is 130; kv_is verdict interrupted; kv_is safety leak; out_lacks "last lines of"
    canary=$(secret_in_quarantine 'ARC[A-Za-z0-9]{29}'); nowhere_but_quarantine "$canary"
}

# ---- the terminal or the output pipe goes away ---------------------------------------------------------------------
case_g05_terminal_hangup_during_test() { # a real closed terminal: SIGHUP, then every terminal write fails (EIO)
    local canary l0 t0
    scen test_hang=1 test_term_echo=canary
    l0=$(ledger_lines); t0=$(teardown_passes)
    run_pty local --run "$RID" --checkout "$SRC" "${FOCUS[@]}" --fixtures --verdict-out "$C/verdict-out.json"
    wait_for test && hang_up
    finish_pty; rc_is 129; kv_is verdict interrupted; kv_is interrupted HUP; kv_is cleanup complete; kv_is abnormal ''
    kv_lacks reasons fixture-abnormal-exit; kv_is safety leak; finalized_once "$l0" "$t0"; none_left
    canary=$(secret_in_quarantine 'ARC[A-Za-z0-9]{29}'); nowhere_but_quarantine "$canary"
}
case_g06_output_pipe_closed_after_test_failure() { # the pipe's reader leaves after the test result; SIGPIPE default, then ignored
    local l0 t0
    scen test_trx=fail.trx test_rc=1
    l0=$(ledger_lines); t0=$(teardown_passes)
    run_pipe '[runner] tests: ' local --run "$RID" --checkout "$SRC" "${FOCUS[@]}" --fixtures --verdict-out "$C/verdict-out.json"
    rc_is 1; kv_is verdict fail; kv_has reasons tests-failed; kv_lacks reasons fixture-abnormal-exit; kv_is abnormal ''
    kv_is cleanup complete; finalized_once "$l0" "$t0"; none_left
    l0=$(ledger_lines); t0=$(teardown_passes)
    PIPE_IGNORED=1 run_pipe '[runner] tests: ' rerun --run "$RID" --verdict-out "$C/verdict-out.json"
    rc_is 1; kv_is attempt 2; kv_is verdict fail; kv_has reasons tests-failed; kv_lacks reasons fixture-abnormal-exit
    finalized_once "$l0" "$t0"; none_left
}
case_g07_output_fails_with_cleanup_failure() { # stdout and stderr fail from the start; cleanup diagnostics are warnings
    local l0 t0
    scen test_trx=fail.trx test_rc=1 rm_fail_sql=1
    l0=$(ledger_lines); t0=$(teardown_passes)
    run_closed local --run "$RID" --checkout "$SRC" "${FOCUS[@]}" --fixtures --verdict-out "$C/verdict-out.json"
    rc_is 1; kv_has reasons tests-failed; kv_has reasons cleanup-incomplete; kv_is cleanup incomplete
    kv_lacks reasons fixture-abnormal-exit; finalized_once "$l0" "$t0"
    run_closed local --run "$RID" --checkout "$SRC" "${FOCUS[@]}" --verdict-out "$C/verdict-out.json"
    rc_is 2; kv_is outVerdict refused
    scen rm_fail_sql=0
    run_closed teardown --run "$RID"; rc_is 0; none_left
    # Only standard output fails: diagnostics still reach standard error, and the lost test-log tail does not stop finalize.
    scen rm_fail_sql=1; l0=$(ledger_lines); t0=$(teardown_passes)
    run_closed --stdout-only rerun --run "$RID" --verdict-out "$C/verdict-out.json"
    rc_is 1; kv_is attempt 2; kv_has reasons cleanup-incomplete; out_has 'cleanup incomplete'; out_lacks 'finalize stopped'
    finalized_once "$l0" "$t0"
    scen rm_fail_sql=0
    run_closed teardown --run "$RID"; rc_is 0; none_left
}
case_g08_ledger_unwritable_output_closed() { # an evidence write that fails stays an error when nobody sees the terminal
    local led t0
    scen test_trx=pass.trx
    local_run; rc_is 0
    led=$APPERTURE_RUNNER_HOME/runs/$RID/attempts.jsonl; rm -f "$led"; mkdir "$led"
    t0=$(teardown_passes)
    run_closed rerun --run "$RID" --verdict-out "$C/verdict-out.json"
    rc_is 3; kv_is attempt 2; kv_is verdict error; kv_has reasons attempts.jsonl
    [ "$(teardown_passes)" -eq $(( t0 + 2 )) ] || bad "$(( $(teardown_passes) - t0 - 1 )) teardown pass(es), expected 1"
    [ -z "$(ls -A "$led")" ] || bad "something was written into the ledger's place"
}
case_g09_finalize_stops_part_way() { # an unexpected failure inside finalize: the EXIT handler never starts it again
    local t0 a
    scen test_trx=pass.trx test_write=canary test_block=quarantine
    t0=$(teardown_passes); RUNS=1; OUT=$C/out.1.txt
    timeout -k 10 300 "$RUNNER" local --run "$RID" --checkout "$SRC" "${FOCUS[@]}" --verdict-out "$C/verdict-out.json" > "$OUT" 2>&1; RC=$?
    rc_is 3; out_has 'finalize stopped'
    a=$APPERTURE_RUNNER_HOME/runs/$RID/attempts/1
    [ ! -e "$a/evidence/verdict.json" ] || bad "a verdict was written although finalize did not complete"
    [ ! -e "$C/verdict-out.json" ] || bad "--verdict-out was written although finalize did not complete"
    [ "$(ledger_lines)" -eq 0 ] || bad "attempts.jsonl was written although finalize did not complete"
    [ "$(teardown_passes)" -eq $(( t0 + 2 )) ] || bad "$(( $(teardown_passes) - t0 - 1 )) teardown pass(es), expected 1"
    none_left
    run teardown --run "$RID"; rc_is 0
    [ ! -e "$APPERTURE_RUNNER_HOME/runs/$RID/state/secrets.lst" ] || bad "teardown left the run's secret list"
}
withheld_record() { # <attempt>: its attempt.json was rejected for quoting the canary, and no record says otherwise
    local a=$APPERTURE_RUNNER_HOME/runs/$RID/attempts/$1
    [ ! -e "$a/evidence/attempt.json" ] || bad "attempt $1: the rejected attempt.json was written again"
    nowhere_but_quarantine "$(canary_given)"
    grep -qF '"attemptRecord":null' "$a/evidence/verdict.json" || bad "attempt $1: verdict.json still names attempt.json as its record"
    [ ! -e "$a/evidence/check.kv" ] || bad "attempt $1: the evidence check that passed the rejected record still stands"
    ! grep -q ' evidence/attempt\.json$' "$a/evidence/SHA256SUMS" || bad "attempt $1: SHA256SUMS lists attempt.json"
    sums_hold "$1"
}
case_g10_rejected_record_stays_withheld() { # a record removed for holding a secret is not written again by a later failure
    local led t0
    # The honesty report's verdict is the canary: the report and its summaries are quarantined, but the attempt record
    # quotes the verdict, so the final check rejects attempt.json. The honesty failure came first and decides.
    scen honesty_verdict=canary
    # Attempt 1: the record is rejected; the ledger works.
    t0=$(teardown_passes); run local --run "$RID" --checkout "$SRC" --honesty --verdict-out "$C/verdict-out.json"
    rc_is 1; kv_is verdict fail; kv_has reasons honesty-failed; kv_has reasons 'record held a secret'
    finalized_once 0 "$t0"; withheld_record 1
    # Attempt 2: the same rejection, then the ledger cannot be written, so its failure handling rewrites the records.
    led=$APPERTURE_RUNNER_HOME/runs/$RID/attempts.jsonl; mv "$led" "$C/attempts.1.jsonl"; mkdir "$led"
    t0=$(teardown_passes); run rerun --run "$RID" --verdict-out "$C/verdict-out.json"
    rc_is 1; kv_is attempt 2; kv_is verdict fail; kv_has reasons 'record held a secret'; kv_has reasons attempts.jsonl
    [ "$(teardown_passes)" -eq $(( t0 + 2 )) ] || bad "$(( $(teardown_passes) - t0 - 1 )) teardown pass(es), expected 1"
    [ -z "$(ls -A "$led")" ] || bad "something was written into the ledger's place"
    withheld_record 2
}
case_g11_canary_in_result_names() { # a secret in a file or folder name fails the attempt like one in a file's content
    local t0 a q
    scen test_trx=pass.trx test_name=canary
    t0=$(teardown_passes); local_run
    rc_is 1; kv_is verdict fail; kv_is safety leak; kv_is testsVerdict pass; kv_has reasons 'output-safety: 5 output(s)'
    kv_has quarantined 'results/test/result-[withheld].txt'; kv_has quarantined 'results/test/dir-[withheld]/sub/inner.txt'
    kv_has quarantined 'results/test/empty-[withheld]/'; kv_has quarantined 'results/test/dir-[withheld]/sub/'
    kv_has quarantined 'results/test/dir-[withheld]/'
    finalized_once 0 "$t0"; nowhere_but_quarantine "$(canary_given)"; sums_hold 1
    a=$APPERTURE_RUNNER_HOME/runs/$RID/attempts/1
    [ -n "$(find "$a/results/test" -name '*pass.trx')" ] || bad "the clean TRX file was not kept"
    [ -f "$a/evidence/attempt.json" ] || bad "the attempt record was withheld although it was clean"
    [ "$(find "$a/results/test" -mindepth 1 -type d | wc -l)" -eq 0 ] || bad "a folder named after the secret is left"
    q=$(find "$a/quarantine" -type f | wc -l); [ "$q" -eq 2 ] || bad "$q file(s) in quarantine/, expected 2"
}
case_g12_cleanup_diagnostic_names_canary() { # a cleanup problem that names a secret is reported with it withheld
    local t0
    scen test_trx=pass.trx test_stray=canary
    t0=$(teardown_passes); local_run
    rc_is 3; kv_is cleanup incomplete; kv_is safety clean; kv_has reasons 'container stray-[withheld] has this run'
    out_has 'warning: cleanup: container stray-[withheld] has this run'; out_has 'teardown --run'
    [ -f "$APPERTURE_RUNNER_HOME/runs/$RID/attempts/1/evidence/attempt.json" ] || bad "the attempt record was withheld"
    finalized_once 0 "$t0"; nowhere_but_quarantine "$(canary_given)"; sums_hold 1
}
case_g13_teardown_diagnostic_names_canary() { # the same in an explicit teardown, while the run's secret list remains
    local canary
    scen test_trx=pass.trx test_write=canary test_block=quarantine test_stray=canary
    RUNS=1; OUT=$C/out.1.txt
    timeout -k 10 300 "$RUNNER" local --run "$RID" --checkout "$SRC" "${FOCUS[@]}" > "$OUT" 2>&1; RC=$?
    rc_is 3; out_has 'finalize stopped'
    [ -s "$APPERTURE_RUNNER_HOME/runs/$RID/state/secrets.lst" ] || bad "the secret list is already gone"
    run teardown --run "$RID"; rc_is 3; out_has 'container stray-[withheld] has this run'; out_has 'teardown incomplete'
    canary=$(canary_given); [ -n "$canary" ] || bad "no canary"
    ! grep -qF -- "$canary" "$C"/out.*.txt || bad "a secret reached the terminal"
    ! grep -qF -- "$canary" "$APPERTURE_RUNNER_HOME/runs/$RID/teardown.jsonl" || bad "a secret is in teardown.jsonl"
    grep -qF 'stray-[withheld]' "$APPERTURE_RUNNER_HOME/runs/$RID/teardown.jsonl" || bad "teardown.jsonl does not name the container"
    [ ! -e "$APPERTURE_RUNNER_HOME/runs/$RID/state/secrets.lst" ] || bad "teardown left the run's secret list"
}
case_h01_teardown_fails_after_failure() {
    scen test_trx=fail.trx test_rc=1 rm_fail_sql=1
    local_run --fixtures; rc_is 1; kv_has reasons tests-failed; kv_has reasons cleanup-incomplete; kv_is cleanup incomplete
    out_has "teardown --run $RID"
    [ -d "$APPERTURE_RUNNER_HOME/runs/$RID/home" ] || bad "caches were removed while a container remained"
    scen rm_fail_sql=0
    run teardown --run "$RID"; rc_is 0; none_left; no_caches_left
    run teardown --run "$RID"; rc_is 0; out_has 'nothing of run'
}
case_h02_teardown_fails_after_pass() {
    scen test_trx=pass.trx rm_fail_sql=1
    local_run --fixtures; rc_is 3; kv_is verdict error; kv_has reasons cleanup-incomplete
    scen rm_fail_sql=0
    run teardown --run "$RID"; rc_is 0; none_left
}
case_h03_network_held_by_another_container() {
    scen test_trx=pass.trx test_attach=apperture-runner-other--probe
    local_run --fixtures; rc_is 3; kv_has reasons 'remove network'
    sed -i '/apperture-runner-other--probe/d' "$FAKE_DOCKER_STATE/networks/apperture-runner-$RID--net/attached"
    run teardown --run "$RID"; rc_is 0; none_left
}

# ---- abnormal fixture termination ----------------------------------------------------------------------------------
case_i01_fixture_died_during_tests() {
    scen test_trx='pass.trx browser.trx' test_kills=sql:1
    verify_run; rc_is 3; kv_is verdict error; kv_has reasons fixture-abnormal-exit; kv_has abnormal "apperture-runner-$RID--sql"
}
case_i02_fixture_killed_at_stop() { scen test_trx='pass.trx browser.trx' stop_exit_sql=137; verify_run; rc_is 3; kv_has reasons fixture-abnormal-exit; }
case_i03_fixture_out_of_memory() { scen test_trx='pass.trx browser.trx' oom_sql=true; verify_run; rc_is 3; kv_has reasons fixture-abnormal-exit; }
case_i04_fixture_missing() { scen test_trx='pass.trx browser.trx' test_removes=sftp; verify_run; rc_is 3; kv_has reasons fixture-abnormal-exit; }
case_i05_fixture_sigterm_exit_is_normal() { scen test_trx='pass.trx browser.trx' stop_exit_sftp=143; verify_run; rc_is 0; kv_is abnormal ''; }
case_i06_local_fixture_died() { scen test_trx=pass.trx test_kills=sftp:255; local_run --fixtures; rc_is 3; kv_has reasons fixture-abnormal-exit; }
case_i07_failure_stays_first() {
    scen test_trx='fail.trx browser.trx' test_rc=1 test_kills=sql:1
    verify_run; rc_is 1; kv_has reasons tests-failed; kv_has reasons fixture-abnormal-exit
}

# ---- runner image: snapshot and package closure --------------------------------------------------------------------
case_j01_image_snapshot_mismatch() { scen probe_snapshot=20261215T000000Z; local_run; rc_is 3; kv_has reasons image-stale; kv_lacks steps test; }
case_j02_image_closure_extra() { scen probe_added_extra=libextra1=1.0-1; local_run; rc_is 3; kv_has reasons image-stale; kv_lacks steps test; }

install_case() { # <expected-exit:0|fail> <snapshot> [scenario lines...]: run image/install-locked.sh against apt stubs
    local want=$1 snap=$2 root=$C/aptroot rc; shift 2
    mkdir -p "$root/etc/apt/sources.list.d" "$root/var/lib/apt/lists" "$C/record"
    printf '# Ubuntu sources have moved to /etc/apt/sources.list.d/ubuntu.sources\n' > "$root/etc/apt/sources.list"
    cat > "$root/etc/apt/sources.list.d/ubuntu.sources" <<'SRC'
Types: deb
URIs: http://archive.ubuntu.com/ubuntu/
Suites: noble noble-updates noble-backports
Components: main universe restricted multiverse
Signed-By: /usr/share/keyrings/ubuntu-archive-keyring.gpg

Types: deb
URIs: http://security.ubuntu.com/ubuntu/
Suites: noble-security
Components: main universe restricted multiverse
Signed-By: /usr/share/keyrings/ubuntu-archive-keyring.gpg
SRC
    printf 'base-files=13ubuntu10.3\nlibc6=2.39-0ubuntu8.6\n' > "$C/dpkg"
    printf '# lock\nlibfoo1=1.0-1\nfoo-data=1.0-1\n' > "$C/lock"
    printf 'inrelease_date=Thu, 17 Dec 2026 20:09:57 UTC\n' > "$C/apt-scenario"
    printf '%s\n' "$@" >> "$C/apt-scenario"
    OUT=$C/out.install.txt
    PATH=$WORK/aptstub/bin:$PATH APT_ROOT=$root RECORD_DIR=$C/record STUB_SCENARIO=$C/apt-scenario STUB_DPKG=$C/dpkg \
        timeout 60 bash "$R/image/install-locked.sh" "$snap" "$C/lock" > "$OUT" 2>&1; rc=$?
    if [ "$want" = 0 ]; then [ "$rc" = 0 ] || bad "install-locked.sh exited $rc: $(tail -n 3 "$OUT" | tr '\n' ' ')"
    else [ "$rc" != 0 ] || bad "install-locked.sh accepted it"; fi
}
case_j03_install_ok() {
    install_case 0 20261218T000000Z
    [ "$(cat "$C/record/snapshot" 2> /dev/null)" = 20261218T000000Z ] || bad "snapshot not recorded"
    [ "$(cat "$C/record/added.lock" 2> /dev/null)" = "$(printf 'foo-data=1.0-1\nlibfoo1=1.0-1')" ] || bad "closure not recorded"
    grep -q '^snapshot.ubuntu.com_ubuntu_20261218T000000Z_dists_noble-security_InRelease' "$C/record/apt-sources.txt" 2> /dev/null || bad "list files not recorded"
    local f; for f in "$C"/aptroot/var/lib/apt/lists/*; do case "${f##*/}" in lock|partial) ;; *) bad "apt list ${f##*/} left in the image" ;; esac; done
    cmp -s "$C/aptroot/etc/apt/sources.list.d/ubuntu.sources" <(sed -n p "$C/aptroot/etc/apt/sources.list.d/ubuntu.sources") || true
    ! grep -q snapshot "$C/aptroot/etc/apt/sources.list.d/ubuntu.sources" || bad "the image's own apt sources were changed"
}
case_j04_install_live_archive_list() { install_case fail 20261218T000000Z extra_list=archive.ubuntu.com_ubuntu_dists_noble-updates_InRelease; grep -q 'snapshot' "$OUT" || bad "no reason given"; }
case_j05_install_other_snapshot() { install_case fail 20261218T000000Z rename_snapshot=20261215T000000Z; }
case_j06_install_index_newer_than_snapshot() { install_case fail 20261218T000000Z 'inrelease_date=Sat, 19 Dec 2026 13:58:24 UTC'; }
case_j07_install_extra_package() { install_case fail 20261218T000000Z install_extra=libextra1=1.0-1; grep -q 'packages.lock' "$OUT" || bad "no reason given"; }
case_j08_install_base_package_changed() { install_case fail 20261218T000000Z install_change=libc6=2.39-0ubuntu9; }
case_j09_install_foreign_source() {
    mkdir -p "$C/aptroot/etc/apt/sources.list.d"
    printf 'Types: deb\nURIs: http://ppa.launchpadcontent.net/x/y/ubuntu/\nSuites: noble\nComponents: main\n' > "$C/aptroot/etc/apt/sources.list.d/extra.sources"
    install_case fail 20261218T000000Z
}
case_j10_install_bad_snapshot_id() { install_case fail 2026-12-18; }

# ---- result helper units -------------------------------------------------------------------------------------------
trx_case() { # <expected-verdict> <files> [helper options...]
    local want=$1 d=$C/trx.$RANDOM f v; shift
    mkdir -p "$d"; for f in $1; do cp "$TESTS/data/$f" "$d/"; done; shift
    pwsh -NoProfile -NonInteractive -File "$R/lib/Get-RunnerResult.ps1" -Trx -ResultsDirectory "$d" -OutJson "$d.json" -OutKv "$d.kv" "$@" > "$d.log" 2>&1 \
        || { bad "helper failed on $*: $(tail -n 2 "$d.log")"; return; }
    v=$(sed -n 's/^verdict=//p' "$d.kv")
    [ "$v" = "$want" ] || bad "TRX verdict '$v', expected '$want' ($(sed -n 's/^reason=//p' "$d.kv"))"
}
case_k01_trx_verdicts() {
    trx_case pass pass.trx
    trx_case fail fail.trx
    trx_case no-tests zero.trx
    trx_case no-tests skipped.trx
    trx_case invalid mismatch.trx
    trx_case invalid not-completed.trx
    trx_case no-results ''
    trx_case incomplete pass.trx -ExpectedAssemblies 'Sample.Tests,Apperture.BrowserTests'
    trx_case incomplete 'pass.trx zero.trx' -RequireEveryFileSelected
    trx_case pass 'pass.trx browser-lowercase.trx' -ExpectedAssemblies 'Sample.Tests,Apperture.BrowserTests' -RequireEveryFileSelected
}
case_k02_evidence_check() {
    local adir=$C/attempt
    mkdir -p "$adir/evidence" "$adir/logs"
    echo '{"ok":true}' > "$adir/evidence/attempt.json"; echo 'log' > "$adir/logs/x.log"
    (cd "$adir" && sha256sum evidence/attempt.json logs/x.log > evidence/SHA256SUMS)
    check() { pwsh -NoProfile -NonInteractive -File "$R/lib/Get-RunnerResult.ps1" -Check -AttemptDirectory "$adir" -Required "$1" -OutKv "$C/check.kv" > /dev/null 2>&1
              sed -n 's/^status=//p' "$C/check.kv"; }
    [ "$(check evidence/attempt.json)" = ok ] || bad "a good attempt failed the check"
    [ "$(check evidence/verdict.json)" = bad ] || bad "a missing required file passed"
    echo 'changed' >> "$adir/logs/x.log"; [ "$(check evidence/attempt.json)" = bad ] || bad "a changed file passed"
    (cd "$adir" && sha256sum evidence/attempt.json logs/x.log > evidence/SHA256SUMS); echo '{bad' > "$adir/evidence/extra.json"
    [ "$(check evidence/attempt.json)" = bad ] || bad "invalid JSON passed"
}

# ---- static checks and status --------------------------------------------------------------------------------------
case_l01_no_destructive_git_or_socket() {
    local f code=("$R/runner.sh" "$R"/lib/* "$R"/image/*)
    ! grep -nE '\bgit(_ro)?( -[cC] [^ ]+)* (reset|clean|checkout|stash|restore|switch)\b' "${code[@]}" || bad "a destructive git command is in the runner"
    ! grep -n 'docker\.sock' "${code[@]}" || bad "the Docker socket is mentioned in the runner"
    for f in "$R/runner.sh" "$R"/lib/*.sh "$R"/image/*.sh "$R"/tests/*.sh "$R/tests/fake-docker"; do bash -n "$f" || bad "syntax: $f"; done
}
case_m01_status() {
    scen test_trx=pass.trx
    local_run; rc_is 0
    run status --run "$RID"; rc_is 0; out_has '"verdict":"pass"'
    RID=never-started; run status --run never-started; rc_is 0; out_has 'no workspace'
}

# ---- main ----------------------------------------------------------------------------------------------------------
main() {
    local fn passed=0 failed=0 names=()
    rm -rf "$WORK"; mkdir -p "$WORK/bin" "$HOME"
    ln -s "$TESTS/fake-docker" "$WORK/bin/docker"
    export PATH=$WORK/bin:$PATH
    make_template; write_records_check; write_apt_stubs
    printf 'runner self-test: %s (fake Docker engine, no network)\n' "$R"
    for fn in $(compgen -A function case_ | LC_ALL=C sort); do
        [ -z "$ONLY" ] || [[ $fn == *"$ONLY"* ]] || continue
        begin "$fn"
        "$fn"
        if [ "$CASE_OK" = true ]; then
            passed=$(( passed + 1 )); printf 'ok      %s\n' "${fn#case_}"
        else
            failed=$(( failed + 1 )); names+=("${fn#case_}"); printf 'FAILED  %s\n' "${fn#case_}"; printf '          %s\n' "${CASE_MSG[@]}"
        fi
    done
    printf '\n%s passed, %s failed%s\n' "$passed" "$failed" "${names[*]:+: ${names[*]}}"
    [ "$failed" -eq 0 ] && [ "$passed" -gt 0 ]
}
main
