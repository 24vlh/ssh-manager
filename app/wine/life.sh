#!/bin/bash
# The sign of life of the program as a person gets it. Its folder lies in /built. It starts, shows its window, goes on after closing, ends at the sign-out and writes nothing outside Data. sshm makes a vault with the .NET that lies beside it.
export WINEDLLOVERRIDES="$WINEDLLOVERRIDES;winedbg.exe=d"; rm -f /tmp/.X9-lock
Xvfb :9 -screen 0 1600x1000x24 -nolisten tcp >/dev/null 2>&1 &
for _ in $(seq 600); do [ -e /tmp/.X11-unix/X9 ] && break; sleep 0.1; done
[ -e /tmp/.X11-unix/X9 ] || { echo "The screen for Wine did not start within a minute."; exit 9; }
bad=0; say() { if [ "$1" = 0 ]; then echo "Passed  $2"; else echo "FAILED  $2${3:+: $3}"; bad=1; fi; }
# The folder has a space in its name, as many have.
here="/tmp/my programs/ssh-manager"; mkdir -p "/tmp/my programs"; cp -r /built "$here"; cd "$here" || exit 9
files() { find . -path ./Data -prune -o -type f -print0 | sort -z | xargs -0 sha256sum; }; before=$(files)
own() { find /root/.wine/drive_c/users -newer /tmp/start -type f ! -path '*/Temp/*' ! -name '*.reg' | grep -i 'ssh\|jsy'; }; touch /tmp/start
# About once in thirty starts Wine has no font yet. Only that is tried again, and it is said.
for try in 1 2 3; do
  wine "SSH Manager.exe" > /tmp/said.txt 2>&1 & seen=''
  for _ in $(seq 600); do seen=$(xdotool search --onlyvisible --name '^SSH Manager$' 2>/dev/null | head -1); [ "$seen" ] && break; sleep 0.1; done
  [ -z "$seen" ] && [ $try != 3 ] && grep -aq 'get_FirstFontFamily' /tmp/said.txt Data/log.txt 2>/dev/null || break
  echo "Wine had no font yet, so the program starts again."; wineserver -k; rm -rf Data/*
done
[ "$seen" ]; say $? "The window opens" "$(grep -av libEGL /tmp/said.txt | head -5)"
sleep 2; echo "        $(xdotool getwindowgeometry "$seen" 2>/dev/null | sed -n 's/.*Geometry: //p') pixels"
runs() { pgrep -f 'SSH Manager.exe' >/dev/null; }
gone() { for _ in $(seq 300); do runs || return 0; sleep 0.1; done; return 1; }
# The keys go on working without the window, so closing it ends nothing. Wine has no window manager here and leaves the picture on the screen, so only the program is asked.
wine taskkill /im "SSH Manager.exe" >/dev/null 2>&1; sleep 3; runs; say $? "Closing the window doesn't end the program"
first=$(pgrep -f 'SSH Manager.exe'); timeout 60 wine "SSH Manager.exe" >/dev/null 2>&1; code=$?
# A start begins itself once more behind its guard, so the process that was started here is over before the one that hands over.
sleep 1; for _ in $(seq 300); do [ "$(pgrep -f 'SSH Manager.exe')" = "$first" ] && break; sleep 0.1; done
[ $code = 0 ] && [ "$(pgrep -f 'SSH Manager.exe')" = "$first" ]; say $? "A second start hands over to the first and ends" "$code"
timeout 60 wineboot -e >/dev/null 2>&1; gone; say $? "Signing out ends the program" "$(pgrep -af 'SSH Manager.exe')"
grep -aq "Started SSH Manager $VERSION," Data/log.txt; say $? "The log names the start with the version" "$(grep -a Started Data/log.txt | head -1)"
[ "$before" = "$(files)" ]; say $? "Nothing changed outside Data"
[ -z "$(own)" ]; say $? "Nothing was written into the account" "$(own | head -5)"
version=$(wine App/sshm.exe --version 2>/dev/null | tr -d '\r'); [[ "$version" == *"$VERSION"* ]]; say $? "sshm says its version" "$version"
printf 'blue kettle on the roof\nblue kettle on the roof\n' | wine App/sshm.exe create 'C:\first.jsyvault' > /tmp/said.txt 2>&1; code=$?
[ $code = 0 ] && [ -s /root/.wine/drive_c/first.jsyvault ]; say $? "sshm makes a vault" "$code $(grep -av libEGL /tmp/said.txt | head -5)"
wineserver -k; exit $bad
