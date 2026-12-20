#!/usr/bin/env bash
# Runs the runner self-test (tests/selftest.sh) in a disposable container from the runner's pinned SDK base image:
# no network, read-only root, the runner folder mounted read-only, the caller's uid, no Docker socket. The runner is
# driven against tests/fake-docker, so no real container, image or network is created.
#
#   tests/run-selftest.sh [--keep <dir>] [case-name-substring]
#
# --keep writes the self-test's work folder (case outputs, records) to <dir> on the host; otherwise it stays in the
# container's memory and is discarded. Exit code: 0 when every case passed.
set -euo pipefail
here=$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd -P)
keep=''
if [ "${1:-}" = --keep ]; then
    [ -n "${2:-}" ] || { echo "--keep needs a folder" >&2; exit 2; }
    mkdir -p "$2"; keep=$(cd "$2" && pwd -P); shift 2
fi
# shellcheck source=runner.conf
. "$here/runner.conf"
docker image inspect "$RUNNER_BASE_IMAGE" > /dev/null 2>&1 || docker pull "$RUNNER_BASE_IMAGE"
mounts=(-v "$here:/runner:ro")
work=/tmp/runner-selftest
if [ -n "$keep" ]; then mounts+=(-v "$keep:/keep"); work=/keep/work; fi
exec docker run --rm --name "apperture-runner-selftest-$$" --label io.apperture.runner.selftest=true \
    --network none --read-only --tmpfs /tmp:rw,exec,size=1g --user "$(id -u):$(id -g)" \
    --security-opt no-new-privileges --cap-drop ALL --memory 3g --pids-limit 2048 \
    -e HOME=/tmp/home -e SELFTEST_WORK="$work" -w /tmp "${mounts[@]}" \
    "$RUNNER_BASE_IMAGE" bash /runner/tests/selftest.sh "${1:-}"
