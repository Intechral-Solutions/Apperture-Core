# shellcheck shell=bash
# Docker operations for runner.sh: images, the run network, step containers, fixtures and teardown.
# Every resource carries the run label and the run name prefix; teardown acts only on resources that have both.
# Sourced only. Uses the run variables that runner.sh sets (RUN_ID, ATTEMPT, PREFIX, the run directories).

LABEL_KEY='io.apperture.runner.run'

# Run a command in the background, append its output to a log, and wait for it. A handled signal interrupts the
# wait; the signal trap then stops the run's containers by label. Returns the command's exit status.
bg_run() { # <log> <command...>
    local log=$1 rc=0; shift
    "$@" >> "$log" 2>&1 < /dev/null &
    CHILD_PID=$!
    wait "$CHILD_PID" || rc=$?
    CHILD_PID=''
    return "$rc"
}

label_args() { # <role> [step]: sets LABEL_ARGS, the --label options every run-owned container carries
    LABEL_ARGS=(--label "$LABEL_KEY=$RUN_ID" --label "io.apperture.runner.attempt=$ATTEMPT" --label "io.apperture.runner.role=$1")
    [ -z "${2:-}" ] || LABEL_ARGS+=(--label "io.apperture.runner.step=$2")
}

# One JSON record per step, kept in STEP_RECORDS.
step_record() { # <name> <image> <exit> <started-epoch> <log-file>
    local name=$1 image=$2 rc=$3 t0=$4 log=$5 secs sum=''
    secs=$(( $(epoch_now) - t0 ))
    [ -f "$log" ] && sum=$(sha256_file "$log")
    STEP_RECORDS+=("$(printf '{"name":%s,"image":%s,"exitCode":%s,"startedUtc":%s,"seconds":%s,"log":%s,"logSha256":%s}' \
        "$(js "$name")" "$(jsn "$image")" "$(jn "$rc")" "$(js "$(date -u -d "@$t0" +%Y-%m-%dT%H:%M:%SZ)")" "$(jn "$secs")" \
        "$(jsn "${log#"$ATTEMPT_DIR/"}")" "$(jsn "$sum")")")
    say "step $name: exit $rc in ${secs}s"
}

# ---- images ------------------------------------------------------------------------------------------------------

# Build the runner image from the pinned inputs and verify what was built. Sets RUNNER_IMAGE_ID and friends.
runner_image_build() {
    local dir="$RUNNER_DIR/image" log="$LOG_DIR/image-build.log" iid="$ATTEMPT_DIR/image.iid" rc=0 t0 label
    RUNNER_INPUTS_SHA256=$({ (cd "$dir" && find . -type f -print0 | LC_ALL=C sort -z | xargs -0 sha256sum --)
        printf 'BASE_IMAGE=%s\nUBUNTU_SNAPSHOT=%s\n' "$RUNNER_BASE_IMAGE" "$RUNNER_UBUNTU_SNAPSHOT"; } | sha256sum | cut -d' ' -f1)
    RUNNER_IMAGE_TAG="$RUNNER_IMAGE_REPO:${RUNNER_INPUTS_SHA256:0:16}"
    rm -f "$iid"
    t0=$(epoch_now)
    bg_run "$log" docker build --provenance=false --sbom=false --iidfile "$iid" \
        --build-arg "BASE_IMAGE=$RUNNER_BASE_IMAGE" --build-arg "UBUNTU_SNAPSHOT=$RUNNER_UBUNTU_SNAPSHOT" \
        --label "io.apperture.runner.inputs-sha256=$RUNNER_INPUTS_SHA256" --label "io.apperture.runner.base=$RUNNER_BASE_IMAGE" \
        --label "io.apperture.runner.ubuntu-snapshot=$RUNNER_UBUNTU_SNAPSHOT" \
        -t "$RUNNER_IMAGE_TAG" -f "$dir/Dockerfile" "$dir" || rc=$?
    step_record image-build "$RUNNER_IMAGE_TAG" "$rc" "$t0" "$log"
    if [ "$rc" -ne 0 ]; then fail "$EXIT_ERROR" "image-build-failed: docker build exited $rc (log logs/image-build.log)"; return 1; fi
    RUNNER_IMAGE_ID=$(cat "$iid" 2>/dev/null) || RUNNER_IMAGE_ID=''
    if ! [[ $RUNNER_IMAGE_ID =~ ^sha256:[0-9a-f]{64}$ ]]; then
        RUNNER_IMAGE_ID=''; fail "$EXIT_ERROR" "image-build-failed: the build wrote no image ID"; return 1
    fi
    label=$(docker image inspect --format '{{index .Config.Labels "io.apperture.runner.inputs-sha256"}}' "$RUNNER_IMAGE_ID" 2>/dev/null) || label=''
    if [ "$label" != "$RUNNER_INPUTS_SHA256" ]; then
        fail "$EXIT_ERROR" "image-stale: image $RUNNER_IMAGE_ID is labelled with inputs '${label:-none}', expected $RUNNER_INPUTS_SHA256"
        RUNNER_IMAGE_ID=''; return 1
    fi
    runner_image_probe
}

# Record the toolchain inside the runner image and check the locked package versions are what is installed.
runner_image_probe() {
    local out="$EVID_DIR/toolchain-runner.txt" rc=0 t0 line pkgs=()
    while IFS= read -r line; do pkgs+=("${line%%=*}"); done < <(grep -v -E '^[[:space:]]*(#|$)' "$RUNNER_DIR/image/packages.lock")
    t0=$(epoch_now)
    label_args probe
    # shellcheck disable=SC2016  # expanded by sh inside the container
    bg_run "$out" docker run --rm --name "${PREFIX}a${ATTEMPT}-probe-runner" "${LABEL_ARGS[@]}" --network none \
        --user "$UIDGID" -e HOME=/tmp -e DOTNET_CLI_TELEMETRY_OPTOUT=1 -e DOTNET_NOLOGO=1 -e POWERSHELL_TELEMETRY_OPTOUT=1 \
        --entrypoint sh "$RUNNER_IMAGE_ID" -c 'echo "sdk $(dotnet --version)"; dotnet --list-runtimes | sed "s/^/runtime /"
            echo "pwsh $(pwsh -NoProfile -Command "\$PSVersionTable.PSVersion.ToString()")"
            . /etc/os-release; echo "os $PRETTY_NAME"
            sed "s/^/snapshot /" /opt/apperture-runner/snapshot; sed "s/^/added /" /opt/apperture-runner/added.lock
            dpkg-query -W -f="package \${Package}=\${Version}\n" "$@"' sh "${pkgs[@]}" || rc=$?
    step_record probe-runner "$RUNNER_IMAGE_ID" "$rc" "$t0" "$out"
    if [ "$rc" -ne 0 ]; then fail "$EXIT_ERROR" "image-probe-failed: exit $rc"; return 1; fi
    # The image must say it was built from the configured snapshot with exactly the locked closure, and hold it.
    line=$(sed -n 's/^snapshot //p' "$out")
    [ "$line" = "$RUNNER_UBUNTU_SNAPSHOT" ] \
        || { fail "$EXIT_ERROR" "image-stale: the image was built from snapshot '${line:-none}', runner.conf pins $RUNNER_UBUNTU_SNAPSHOT"; return 1; }
    if [ "$(sed -n 's/^added //p' "$out" | LC_ALL=C sort)" != "$(grep -v -E '^[[:space:]]*(#|$)' "$RUNNER_DIR/image/packages.lock" | LC_ALL=C sort)" ]; then
        fail "$EXIT_ERROR" "image-stale: the packages the image added differ from image/packages.lock"; return 1
    fi
    while IFS= read -r line; do
        grep -qxF "package $line" "$out" || { fail "$EXIT_ERROR" "image-stale: locked package $line is not what the image holds"; return 1; }
    done < <(grep -v -E '^[[:space:]]*(#|$)' "$RUNNER_DIR/image/packages.lock")
    RUNNER_SDK=$(sed -n 's/^sdk //p' "$out")
}

# Make sure a digest-pinned image is present (pull by digest when it is not) and print its local image ID.
pinned_image_id() { # <reference> <log>
    local ref=$1 log=$2 id rc=0
    if ! id=$(docker image inspect --format '{{.Id}}' "$ref" 2>/dev/null); then
        bg_run "$log" docker pull "$ref" || rc=$?
        [ "$rc" -eq 0 ] || return 1
        id=$(docker image inspect --format '{{.Id}}' "$ref" 2>/dev/null) || return 1
    fi
    printf '%s' "$id"
}

# ---- network and steps -------------------------------------------------------------------------------------------

network_create() {
    if ! docker network create --driver bridge --label "$LABEL_KEY=$RUN_ID" --label io.apperture.runner.role=network \
            "$NET_NAME" > /dev/null 2>> "$LOG_DIR/network.log"; then
        fail "$EXIT_ERROR" "network-create-failed: $NET_NAME (log logs/network.log)"; return 1
    fi
}

# Run one step in a fresh disposable container. The container sees only the checkout, the package folder (shared by
# local runs, own for a verification), this run's HOME, this attempt's results folder and the run network. Downloads are
# unpacked into the package folder; the HTTP cache of the same files stays in the container and goes with it.
# Usage: run_step <name> <image> <timeout> [opts] -- <cmd>
run_step() {
    local name=$1 image=$2 limit=$3 opts=() rc=0 t0 log; shift 3
    while [ $# -gt 0 ] && [ "$1" != -- ]; do opts+=("$1"); shift; done
    shift
    log="$LOG_DIR/$name.log"
    mkdir -p "$RUN_DIR/home" "$PACKAGES_DIR" "$SCRATCH_DIR" "$RESULTS_DIR"
    printf '== %s step %s image %s\n' "$(utc_now)" "$name" "$image" > "$log"
    t0=$(epoch_now)
    CURRENT_STEP=$name
    label_args step "$name"
    bg_run "$log" docker run --rm --name "${PREFIX}a${ATTEMPT}-$name" "${LABEL_ARGS[@]}" \
        --network "$NET_NAME" --user "$UIDGID" --memory "$STEP_MEMORY" --cpus "$STEP_CPUS" --pids-limit "$STEP_PIDS" \
        --security-opt no-new-privileges \
        -v "$CHECKOUT:/src" -v "$PACKAGES_DIR:/nuget" -v "$SCRATCH_DIR:/nuget-scratch" -v "$RUN_DIR/home:/home/runner" \
        -v "$RESULTS_DIR:/results" -e NUGET_SCRATCH=/nuget-scratch -e NUGET_HTTP_CACHE_PATH=/tmp/nuget-http \
        -e HOME=/home/runner -e DOTNET_CLI_HOME=/home/runner -e NUGET_PACKAGES=/nuget -e DOTNET_CLI_TELEMETRY_OPTOUT=1 \
        -e DOTNET_NOLOGO=1 -e POWERSHELL_TELEMETRY_OPTOUT=1 -e TERM=dumb -w /src "${opts[@]}" \
        "$image" timeout --signal=TERM --kill-after=60 "$limit" "$@" || rc=$?
    CURRENT_STEP=''
    printf '== %s exit %s\n' "$(utc_now)" "$rc" >> "$log"
    step_record "$name" "$image" "$rc" "$t0" "$log"
    return "$rc"
}

# Classify a non-zero step exit. Test failures are FAIL; a container that did not run or did not finish is ERROR.
step_failed() { # <name> <exit> <fail-reason>
    case $2 in
        124) fail "$EXIT_ERROR" "$1-timeout: the step exceeded its time limit" ;;
        125|126|127) fail "$EXIT_ERROR" "$1-not-run: docker or the container could not start the command (exit $2)" ;;
        137) fail "$EXIT_ERROR" "$1-killed: the container was killed (exit 137, out of memory or forced stop)" ;;
        *) fail "${4:-$EXIT_FAIL}" "$3 (exit $2)" ;;
    esac
}

# Run Get-RunnerResult.ps1 in a disposable container with no network: it reads this attempt's folder only.
helper() { # <log> <arguments...>
    local log=$1; shift
    HELPER_N=$(( ${HELPER_N:-0} + 1 ))
    label_args helper
    bg_run "$log" docker run --rm --name "${PREFIX}a${ATTEMPT}-helper$HELPER_N" "${LABEL_ARGS[@]}" --network none --read-only \
        --tmpfs /tmp:rw,size=64m --user "$UIDGID" --security-opt no-new-privileges -e HOME=/tmp \
        -e POWERSHELL_TELEMETRY_OPTOUT=1 -e DOTNET_CLI_TELEMETRY_OPTOUT=1 \
        -v "$RUNNER_DIR/lib:/runner:ro" -v "$ATTEMPT_DIR:/attempt" \
        "$RUNNER_IMAGE_ID" pwsh -NoProfile -NonInteractive -File /runner/Get-RunnerResult.ps1 "$@"
}

# Read key=value output of the helper into variables named <prefix><KEY>, accepting only expected keys.
read_kv() { # <file> <prefix> <key>...
    local file=$1 prefix=$2 k v want; shift 2
    for want in "$@"; do printf -v "$prefix$want" '%s' ''; done
    [ -f "$file" ] || return 1
    while IFS='=' read -r k v; do
        for want in "$@"; do [ "$k" = "$want" ] && printf -v "$prefix$want" '%s' "$v"; done
    done < "$file"
}

# ---- fixtures ----------------------------------------------------------------------------------------------------

# Start run-owned SQL Server (and SFTP unless the browser suite), generate their credentials, and prove each ready.
fixtures_up() { # <with-sftp:true|false>
    local with_sftp=$1 sp fp rc=0 t0 i ident='' banner='' ports mounts
    [ -n "$SQL_IMAGE" ] || { fail "$EXIT_REFUSED" "fixture-config-missing: SQL_IMAGE"; return 1; }
    if [ "$with_sftp" = true ] && [ -z "$SFTP_IMAGE" ]; then fail "$EXIT_REFUSED" "fixture-config-missing: SFTP_IMAGE"; return 1; fi
    FIXTURES_USED=true; FIXTURE_SFTP=$with_sftp
    sp="Q$(random_token 12)k7$(random_token 13)"; fp="Q$(random_token 12)k7$(random_token 13)"
    SQL_HOSTNAME="sql$(random_token 8 | tr 'A-Z' 'a-z')"
    printf '%s\n%s\n' "$sp" "$fp" >> "$STATE_DIR/secrets.lst"; load_secrets "$STATE_DIR/secrets.lst"
    printf 'ACCEPT_EULA=Y\nMSSQL_SA_PASSWORD=%s\nMSSQL_MEMORY_LIMIT_MB=%s\n' "$sp" "$SQL_ENGINE_MEMORY_MB" > "$STATE_DIR/sql.env"
    printf 'SQLCMDPASSWORD=%s\n' "$sp" > "$STATE_DIR/sqlprobe.env"
    printf 'SFTP_USERS=apperture:%s:1001:100:upload\n' "$fp" > "$STATE_DIR/sftp.env"
    {
        printf 'APPERTURE_TEST_SQL_CONNECTION_STRING=Server=%s,1433;User Id=sa;Password=%s;TrustServerCertificate=True;Initial Catalog=Apperture;\n' "$SQL_NAME" "$sp"
        printf 'APPERTURE_TEST_SQL=Server=%s,1433;User Id=sa;Password=%s;TrustServerCertificate=True;Initial Catalog=Apperture_ManagementGovernanceTests;\n' "$SQL_NAME" "$sp"
        printf 'APPERTURE_TEST_SFTP_HOST=%s\nAPPERTURE_TEST_SFTP_PORT=22\nAPPERTURE_TEST_SFTP_USERNAME=apperture\nAPPERTURE_TEST_SFTP_PASSWORD=%s\n' "$SFTP_NAME" "$fp"
    } > "$STATE_DIR/tests.env"
    printf 'APPERTURE_TEST_SQL_CONNECTION_STRING=Server=%s,1433;User Id=sa;Password=%s;TrustServerCertificate=True;Initial Catalog=Apperture;\n' "$SQL_NAME" "$sp" > "$STATE_DIR/tests-browser.env"
    unset sp fp
    SQL_IMAGE_ID=$(pinned_image_id "$SQL_IMAGE" "$LOG_DIR/fixtures.log") || { fail "$EXIT_ERROR" "image-pull-failed: $SQL_IMAGE"; return 1; }
    t0=$(epoch_now)
    label_args sql
    if ! docker run -d --name "$SQL_NAME" --hostname "$SQL_HOSTNAME" "${LABEL_ARGS[@]}" --network "$NET_NAME" --restart no --init \
            --memory "$SQL_MEMORY" --entrypoint /opt/mssql/bin/sqlservr --env-file "$STATE_DIR/sql.env" "$SQL_IMAGE" \
            >> "$LOG_DIR/fixtures.log" 2>&1; then
        fail "$EXIT_ERROR" "sql-start-failed (log logs/fixtures.log)"; return 1
    fi
    FIXTURES_STARTED+=("$SQL_NAME")
    if [ "$with_sftp" = true ]; then
        SFTP_IMAGE_ID=$(pinned_image_id "$SFTP_IMAGE" "$LOG_DIR/fixtures.log") || { fail "$EXIT_ERROR" "image-pull-failed: $SFTP_IMAGE"; return 1; }
        label_args sftp
        if ! docker run -d --name "$SFTP_NAME" "${LABEL_ARGS[@]}" --network "$NET_NAME" --restart no --memory "$SFTP_MEMORY" \
                --env-file "$STATE_DIR/sftp.env" "$SFTP_IMAGE" >> "$LOG_DIR/fixtures.log" 2>&1; then
            fail "$EXIT_ERROR" "sftp-start-failed (log logs/fixtures.log)"; return 1
        fi
        FIXTURES_STARTED+=("$SFTP_NAME")
    fi
    # SQL readiness inside its own container. The password comes from the container's environment, never an argument.
    SQL_READY_SECONDS_TAKEN=''
    for (( i = 0; i < SQL_READY_SECONDS / 2; i++ )); do
        # shellcheck disable=SC2016
        if timeout 20 docker exec "$SQL_NAME" sh -c 'SQLCMDPASSWORD="$MSSQL_SA_PASSWORD" /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -l 5 -h -1 -W -b -Q "SET NOCOUNT ON; SELECT 1"' \
                >> "$LOG_DIR/fixtures.log" 2>&1; then
            SQL_READY_SECONDS_TAKEN=$(( $(epoch_now) - t0 )); break
        fi
        sleep 2
    done
    [ -n "${SQL_READY_SECONDS_TAKEN:-}" ] || { fail "$EXIT_ERROR" "sql-not-ready: no login within ${SQL_READY_SECONDS}s"; return 1; }
    # SQL identity over the run network, by the name the tests use.
    label_args probe
    ident=$(timeout 60 docker run --rm --name "${PREFIX}a${ATTEMPT}-probe-sql" "${LABEL_ARGS[@]}" --network "$NET_NAME" \
        --env-file "$STATE_DIR/sqlprobe.env" --entrypoint /opt/mssql-tools18/bin/sqlcmd "$SQL_IMAGE" \
        -S "$SQL_NAME,1433" -U sa -C -l 15 -h -1 -W -b \
        -Q "SET NOCOUNT ON; SELECT CONCAT(@@SERVERNAME, '|', CAST(SERVERPROPERTY('ProductVersion') AS nvarchar(40)), '|', CAST(SERVERPROPERTY('ProductUpdateLevel') AS nvarchar(20)), '|', CAST(SERVERPROPERTY('Edition') AS nvarchar(60)))" \
        2>> "$LOG_DIR/fixtures.log" | tr -d '\r' | sed -n '1p') || ident=''
    SQL_IDENTITY=$ident
    if [ "${ident%%|*}" != "$SQL_HOSTNAME" ]; then
        fail "$EXIT_ERROR" "sql-identity: $SQL_NAME,1433 answered as '${ident%%|*}', expected this run's server $SQL_HOSTNAME"; return 1
    fi
    # SFTP readiness over the run network: the SSH banner, from the runner image (not the browser image).
    if [ "$with_sftp" = true ]; then
        label_args probe
        # shellcheck disable=SC2016
        banner=$(timeout $(( SFTP_READY_SECONDS + 30 )) docker run --rm --name "${PREFIX}a${ATTEMPT}-probe-sftp" "${LABEL_ARGS[@]}" \
            --network "$NET_NAME" --user "$UIDGID" --entrypoint bash "$RUNNER_IMAGE_ID" -c '
                for i in $(seq 1 "$2"); do
                    b=$(timeout 6 bash -c '"'"'exec 3<>"/dev/tcp/$0/22" || exit 1; IFS= read -r -t 5 l <&3 || exit 1; printf "%s" "$l"'"'"' "$1" 2>/dev/null) \
                        && [ -n "$b" ] && { printf "%s\n" "$b"; exit 0; }
                    sleep 1
                done; exit 1' bash "$SFTP_NAME" "$SFTP_READY_SECONDS" 2>> "$LOG_DIR/fixtures.log" | tr -d '\r' | sed -n '1p') || banner=''
        SFTP_BANNER=$banner
        case "$banner" in SSH-2.0-*) ;; *) fail "$EXIT_ERROR" "sftp-not-ready: no SSH banner from $SFTP_NAME:22 within ${SFTP_READY_SECONDS}s"; return 1 ;; esac
    fi
    # No host ports and no mounts on either fixture.
    local fixtures=("$SQL_NAME"); [ "$with_sftp" = true ] && fixtures+=("$SFTP_NAME")
    for i in "${fixtures[@]}"; do
        ports=$(docker port "$i" 2>/dev/null) || ports='?'
        mounts=$(docker inspect --format '{{len .Mounts}}' "$i" 2>/dev/null) || mounts='?'
        if [ -n "$ports" ] || [ "$mounts" != 0 ]; then
            fail "$EXIT_ERROR" "fixture-unsafe: $i has published ports [${ports//$'\n'/ }] or mounts [$mounts]"; return 1
        fi
    done
    FIXTURES_READY=true
    say "fixtures ready: SQL $SQL_NAME (${ident#*|}) in ${SQL_READY_SECONDS_TAKEN}s${banner:+; SFTP $SFTP_NAME $banner}"
}

# ---- teardown ----------------------------------------------------------------------------------------------------

# Stop and remove this run's containers and network and delete its credential files. Acts only on resources with the
# run label and the run name prefix. Sets CLEANUP_STATUS, CLEANUP_ACTIONS, CLEANUP_PROBLEMS, ABNORMAL_EXITS.
teardown_resources() {
    local names name info running role code oom net nets n
    CLEANUP_ACTIONS=(); CLEANUP_PROBLEMS=(); ABNORMAL_EXITS=(); TEARDOWN_SEEN=()
    load_secrets "$STATE_DIR/secrets.lst"    # an explicit teardown learns them here; finalize knows them already
    if names=$(docker ps -a --filter "label=$LABEL_KEY=$RUN_ID" --format '{{.Names}}' 2>/dev/null); then
        for name in $names; do
            case "$name" in "$PREFIX"*) ;; *) CLEANUP_PROBLEMS+=("container $name has this run's label but not its name prefix: left alone"); continue ;; esac
            info=$(docker inspect --format '{{.State.Running}} {{.State.ExitCode}} {{.State.OOMKilled}} {{index .Config.Labels "io.apperture.runner.role"}}' "$name" 2>/dev/null) \
                || { CLEANUP_ACTIONS+=("$name already gone"); continue; }
            read -r running code oom role <<< "$info"
            TEARDOWN_SEEN+=("$name")
            # A fixture must still be running when teardown starts: anything else means it ended during the run.
            if { [ "$role" = sql ] || [ "$role" = sftp ]; } && [ "$running" != true ]; then
                ABNORMAL_EXITS+=("$name had stopped before teardown (exit $code, out of memory: $oom)")
            fi
            if [ "$running" = true ]; then
                timeout $(( STOP_GRACE_SECONDS + 30 )) docker stop -t "$STOP_GRACE_SECONDS" "$name" > /dev/null 2>&1 \
                    || CLEANUP_PROBLEMS+=("stop $name failed")
            fi
            if ! info=$(docker inspect --format '{{.State.ExitCode}} {{.State.OOMKilled}}' "$name" 2>/dev/null); then
                CLEANUP_ACTIONS+=("$name stopped and removed itself"); continue
            fi
            read -r code oom <<< "$info"
            # A graceful stop ends with 0, or 143 when the process ended on the SIGTERM itself; 137 means it was killed.
            if [ "$running" = true ] && { [ "$role" = sql ] || [ "$role" = sftp ]; } \
                    && { [ "$oom" = true ] || { [ "$code" != 0 ] && [ "$code" != 143 ]; }; }; then
                ABNORMAL_EXITS+=("$name exited $code when stopped (out of memory: $oom)")
            fi
            if docker rm -v "$name" > /dev/null 2>&1; then
                CLEANUP_ACTIONS+=("$name stopped (exit $code) and removed")
            else
                for n in 1 2 3 4 5; do docker inspect "$name" > /dev/null 2>&1 || break; sleep 1; done
                if docker inspect "$name" > /dev/null 2>&1; then CLEANUP_PROBLEMS+=("remove $name failed");
                else CLEANUP_ACTIONS+=("$name stopped (exit $code) and removed itself"); fi
            fi
        done
    else
        CLEANUP_PROBLEMS+=("cannot list this run's containers")
    fi
    if nets=$(docker network ls --filter "label=$LABEL_KEY=$RUN_ID" --format '{{.Name}}' 2>/dev/null); then
        for net in $nets; do
            if [ "$net" != "$NET_NAME" ]; then CLEANUP_PROBLEMS+=("network $net has this run's label but not its name: left alone"); continue; fi
            if docker network rm "$net" > /dev/null 2>&1; then CLEANUP_ACTIONS+=("network $net removed")
            else CLEANUP_PROBLEMS+=("remove network $net failed (another container may still be attached)"); fi
        done
    else
        CLEANUP_PROBLEMS+=("cannot list this run's networks")
    fi
    rm -f "$STATE_DIR"/*.env
    if compgen -G "$STATE_DIR/*.env" > /dev/null; then CLEANUP_PROBLEMS+=("credential files remain in $STATE_DIR"); fi
    if [ ${#CLEANUP_PROBLEMS[@]} -eq 0 ]; then CLEANUP_STATUS=complete; else CLEANUP_STATUS=incomplete; fi
    # Names come from the engine and can be anything a container chose: withhold secrets before any report or record.
    mask_secrets CLEANUP_ACTIONS CLEANUP_PROBLEMS ABNORMAL_EXITS
}

# Delete what this run downloaded or generated and nobody needs again: its HOME and its own package folders. Results,
# logs and records are in attempts/ and stay; the shared packages and other runs are never touched. Call it only after
# the run's containers are gone. A folder that cannot be removed costs space, not the result, so it is a warning.
remove_run_caches() {
    local d left=()
    [ "$CLEANUP_STATUS" = complete ] || return 0    # a container may still use them; 'teardown' removes them later
    for d in home nuget nuget-scratch; do
        [ -d "$RUN_DIR/$d" ] || continue
        if rm -rf -- "${RUN_DIR:?}/$d" 2>/dev/null; then CLEANUP_ACTIONS+=("$d folder removed"); else left+=("$d"); fi
    done
    if [ ${#left[@]} -gt 0 ]; then
        WARNINGS+=("could not remove ${left[*]} in $RUN_DIR"); warn "${WARNINGS[-1]}"
    fi
}

cleanup_report() {
    local a
    for a in "${ABNORMAL_EXITS[@]}"; do warn "abnormal fixture exit: $a"; done
    if [ "$CLEANUP_STATUS" != complete ]; then
        for a in "${CLEANUP_PROBLEMS[@]}"; do warn "cleanup: $a"; done
        warn "cleanup incomplete. Retry with: $RUNNER_CMD teardown --run $RUN_ID"
        warn "inspect with: docker ps -a --filter label=$LABEL_KEY=$RUN_ID; docker network ls --filter label=$LABEL_KEY=$RUN_ID"
    fi
}
