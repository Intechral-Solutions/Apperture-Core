# Apperture development runner image. Built only by scripts/dev/container/runner.sh, which passes the pins from
# runner.conf and labels the result with the hash of every file in this folder and both pins. No source, no
# credentials, no project files.
ARG BASE_IMAGE
FROM ${BASE_IMAGE}
ARG UBUNTU_SNAPSHOT
COPY packages.lock install-locked.sh /opt/apperture-runner/
# Install exactly the locked packages from the pinned archive snapshot, and nothing else (see install-locked.sh).
RUN bash /opt/apperture-runner/install-locked.sh "${UBUNTU_SNAPSHOT}" /opt/apperture-runner/packages.lock
