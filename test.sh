#!/bin/bash
# The tests that need no Windows: test.sh [engine|desk] [CLASS…]. Without a word both run completely. Every class runs in its own process and its own box, AT_ONCE of them side by side, 6 without it.
# SECONDS_ALLOWED = the time for one class, 900 without it. The complete words of a run stand in results/PART/CLASS.txt.
# The box: a network of its own, an empty home, and nothing of this computer except its programs. So no server, key or setting of the person who works here can be reached, whatever a test does.
# ssh asks the system for the home and ignores HOME, so an empty HOME alone would be too little. The files of root belong to nobody in there, and ssh refuses such a configuration, so /etc/ssh is empty.
. "$(dirname "${BASH_SOURCE[0]}")/work.sh"
[ $# = 0 ] && { "$project/test.sh" engine & one=$!; "$project/test.sh" desk; two=$?; wait $one; exit $(($? + two)); }
part=$1; shift
case "$part" in
  engine) where=engine/Tests name=SshManager.Core.Tests space=SshManager.Tests;;
  desk) where=app/Desk.Tests name=SshManager.Desk.Tests space=SshManager.Window.Tests;;
  *) echo "engine or desk?" >&2; exit 2;;
esac
allowed=${SECONDS_ALLOWED:-900}
# Three tests compare with the files of the real PuTTYgen. Without it they are skipped.
export SSHM_PUTTYGEN=${SSHM_PUTTYGEN:-$(command -v puttygen)} SSHM_PPK=${SSHM_PPK:-}

# One class in its box. It runs from a copy that all classes of a run share and none can change.
one() {
  # The path of a socket has at most 108 letters. So inside the box the folder of the class has a short name, wherever this project lies.
  local class=$1 here=$runs/$1 home=/tmp/t code box
  mkdir -p "$here"
  if command -v bwrap >/dev/null; then
    box=(bwrap --unshare-all --die-with-parent --new-session --ro-bind / / --dev /dev --proc /proc --tmpfs /tmp --tmpfs /run --tmpfs /etc/ssh --tmpfs "$HOME")
    for place in /mnt /media "/$(cut -d/ -f2 <<< "$here")"; do [ -d "$place" ] && [[ "$HOME/" != "$place/"* ]] && box+=(--tmpfs "$place"); done
    box+=(--ro-bind "$DOTNET_ROOT" "$DOTNET_ROOT" --ro-bind "$runs/program" "$runs/program" --bind "$here" "$home" --chdir "$home")
    for place in "$SSHM_PPK" "${SSHM_PUTTYGEN%/*}"; do [ -n "$place" ] && box+=(--ro-bind "$place" "$place"); done
  elif [ "${CI:-}" ]; then box=() home=$here
  else echo "The tests need the program bwrap, in the package bubblewrap. Without it they could reach your own keys and settings." >&2; return 1; fi
  "${limit[@]}" env HOME="$home" TMPDIR="$home" timeout "$allowed" "${box[@]}" "$DOTNET_ROOT/dotnet" "$runs/program/$name.dll" -noLogo -noColor -class "$space.$class" > "$results/$class.txt" 2>&1; code=$?
  [ $code = 124 ] && echo "STOPPED after $allowed seconds. This class proves nothing." >> "$results/$class.txt"
  echo "$code" > "$results/$class.code"
}

bring; cd "$copy" || exit 1
build build "$where" -c Release || exit 1
# Another build can begin while the tests run, and another run of the same part as well.
runs=$WORK/run/$part-$$ results=$WORK/results/$part; mkdir -p "$runs" "$results"; trap 'rm -rf "$runs"' EXIT
cp -r "artifacts/bin/$name/release" "$runs/program"; exec 8>&-
if [ $# = 0 ]; then
  rm -f "$results"/*
  mapfile -t classes < <("$DOTNET_ROOT/dotnet" "$runs/program/$name.dll" -noLogo -noColor -list classes | tr -d '\r' | sed -n "s/^ *$space\.\([A-Za-z0-9]*\)$/\1/p" | sort -u)
  [ ${#classes[@]} -gt 3 ] || { echo "The program names no classes." >&2; exit 1; }
else classes=("$@"); fi
for class in "${classes[@]}"; do
  while [ "$(jobs -rp | wc -l)" -ge "${AT_ONCE:-6}" ]; do wait -n; done
  one "$class" &
done
wait

total=0 failed=0 skipped=0 bad=0
for class in "${classes[@]}"; do
  read -r t e f s seconds < <(sed -nE 's/.*Total: ([0-9]+), Errors: ([0-9]+), Failed: ([0-9]+), Skipped: ([0-9]+).*Time: ([0-9.]+)s.*/\1 \2 \3 \4 \5/p' "$results/$class.txt" | tail -1)
  # A class that ran no test proves nothing, and one that ended without its last line even less.
  if [ "$(cat "$results/$class.code")" != 0 ] || [ "${t:-0}" = 0 ]; then
    bad=1; echo "== $class: not in order"; grep -avE '^\s*$|MethodBaseInvoker|InvokeMethod|at System\.|at Xunit' "$results/$class.txt" | cut -c1-600 | tail -"${LINES_SHOWN:-45}"
  fi
  total=$((total + ${t:-0})) failed=$((failed + ${f:-0} + ${e:-0})) skipped=$((skipped + ${s:-0}))
  printf '%s %s tests, %s failed, %s skipped, %s s\n' "$class" "${t:-0}" "$((${f:-0} + ${e:-0}))" "${s:-0}" "${seconds:-?}" >> "$runs/all"
done
column -t "$runs/all" 2>/dev/null || cat "$runs/all"
if [ $bad = 1 ] && grep -qF 'unshare: unshare failed' "$results"/*.txt; then
  echo "This Linux allows no second box inside the box of a test, and a test that starts a server needs one. On Ubuntu 26.04 and later a rule for bwrap does this. This takes it away until the next start: sudo apparmor_parser --remove /etc/apparmor.d/bwrap-userns-restrict"
fi
echo "$part: ${#classes[@]} classes, $total tests, $failed failed, $skipped skipped."
exit $bad
