#!/usr/bin/env bash
# Installs exactly the packages in packages.lock from one Ubuntu archive snapshot, during the runner image build.
#   install-locked.sh <snapshot YYYYMMDDTHHMMSSZ> <packages.lock>
# Fails unless: the image's apt sources are the Ubuntu archive and security archive only; apt read every index from
# https://snapshot.ubuntu.com/ubuntu/<snapshot>/ and from nothing else; no index is dated after the snapshot; the
# packages added are exactly the lock; and no package already in the image changed. The image's own apt sources are
# left as they are. Records the result in /opt/apperture-runner (snapshot, added.lock, apt-sources.txt), which the
# runner checks at every run. APT_ROOT and RECORD_DIR exist for the self-test only.
set -euo pipefail
export LC_ALL=C
snap=${1:-}; lock=${2:-}
root=${APT_ROOT:-}; record=${RECORD_DIR:-/opt/apperture-runner}
lists=$root/var/lib/apt/lists; etc=$root/etc/apt
die() { printf 'install-locked: %s\n' "$*" >&2; exit 1; }

[[ $snap =~ ^[0-9]{8}T[0-9]{6}Z$ ]] || die "the snapshot '$snap' is not YYYYMMDDTHHMMSSZ"
[ -f "$lock" ] || die "no lock file $lock"
snap_epoch=$(date -u -d "${snap:0:4}-${snap:4:2}-${snap:6:2}T${snap:9:2}:${snap:11:2}:${snap:13:2}Z" +%s)
work=$(mktemp -d); trap 'rm -rf "$work"' EXIT
grep -v -E '^[[:space:]]*(#|$)' "$lock" | sort > "$work/expected"
[ -s "$work/expected" ] || die "the lock lists no package"

# 1. The image's sources must be the Ubuntu archives only; build a snapshot-only copy of them.
mkdir -p "$work/sources.list.d"
! grep -v -E '^[[:space:]]*(#|$)' "$etc/sources.list" 2> /dev/null | grep -q . || die "unexpected apt source in $etc/sources.list"
for f in "$etc"/sources.list.d/*; do
    [ -e "$f" ] || continue
    case "$f" in *.sources) ;; *) die "unexpected apt source file $f" ;; esac
    while read -r u; do
        [[ $u =~ ^https?://(archive|security)\.ubuntu\.com/ubuntu/?$ ]] || die "unexpected apt source $u in $f"
    done < <(sed -n 's/^URIs:[[:space:]]*//p' "$f" | tr ' ' '\n' | grep .)
    sed -E "s#^URIs:.*#URIs: https://snapshot.ubuntu.com/ubuntu/$snap/#" "$f" > "$work/sources.list.d/${f##*/}"
done
compgen -G "$work/sources.list.d/*.sources" > /dev/null || die "no apt sources found in $etc/sources.list.d"
apt=(-o "Dir::Etc::SourceParts=$work/sources.list.d" -o Dir::Etc::SourceList=/dev/null)

# 2. Indexes: from the snapshot only, none newer than the snapshot.
dpkg-query -W -f='${Package}=${Version}\n' | sort > "$work/before"
apt-get "${apt[@]}" update
: > "$work/lists"
for f in "$lists"/*; do
    n=${f##*/}
    case "$n" in lock|partial|auxfiles) continue ;; esac
    [[ $n == snapshot.ubuntu.com_ubuntu_${snap}_dists_* ]] || die "index $n is not from snapshot $snap"
    echo "$n" >> "$work/lists"
done
grep -q '_InRelease$' "$work/lists" || die "no InRelease index from snapshot $snap"
while read -r n; do
    d=$(sed -n 's/^Date:[[:space:]]*//p' "$lists/$n" | head -n 1)
    e=$(date -u -d "$d" +%s 2> /dev/null) || die "index $n has no readable Date ('$d')"
    [ "$e" -le "$snap_epoch" ] || die "index $n is dated $d, after snapshot $snap"
    printf '%s Date: %s sha256 %s\n' "$n" "$d" "$(sha256sum < "$lists/$n" | cut -d' ' -f1)" >> "$work/inrelease"
done < <(grep '_InRelease$' "$work/lists")

# 3. Install exactly the lock; nothing else may be added or changed.
xargs -a "$work/expected" apt-get "${apt[@]}" install -y --no-install-recommends
dpkg-query -W -f='${Package}=${Version}\n' | sort > "$work/after"
comm -13 "$work/before" "$work/after" > "$work/added"
comm -23 "$work/before" "$work/after" > "$work/changed"
if ! cmp -s "$work/expected" "$work/added" || [ -s "$work/changed" ]; then
    { echo "install-locked: installed packages differ from packages.lock (< lock, > installed; then changed base packages):"
      diff "$work/expected" "$work/added" || true; cat "$work/changed"; } >&2
    exit 1
fi

# 4. Record what was used, then leave no index in the image.
mkdir -p "$record"
printf '%s\n' "$snap" > "$record/snapshot"
cp "$work/added" "$record/added.lock"
{ echo "# apt sources used (snapshot $snap)"; cat "$work/sources.list.d"/*.sources
  echo "# indexes"; cat "$work/lists"; echo "# InRelease"; cat "$work/inrelease"
  echo "# policy"; while read -r p; do apt-cache "${apt[@]}" policy "${p%%=*}"; done < "$work/expected"; } > "$record/apt-sources.txt"
rm -rf "${lists:?}"/*
mkdir -p "$lists/partial"
echo "install-locked: $(wc -l < "$work/added") package(s) from snapshot $snap, exactly packages.lock"
