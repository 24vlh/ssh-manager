#!/bin/bash
# Start the checks inside the container. A run that hangs ends after LIMIT seconds.
rm -f /tmp/.X9-lock
# A program that falls over ends at once. Without this the debugger of Wine waits for somebody until LIMIT.
export WINEDLLOVERRIDES="$WINEDLLOVERRIDES;winedbg.exe=d"
Xvfb :9 -screen 0 1600x1000x24 -nolisten tcp >/dev/null 2>&1 &
# On a busy computer the screen needs longer. Without it every window ends with the words "Success.", which look like a fault of the app.
for _ in $(seq 600); do [ -e /tmp/.X11-unix/X9 ] && break; sleep 0.1; done
[ -e /tmp/.X11-unix/X9 ] || { echo "The screen for Wine did not start within a minute."; exit 9; }
# About once in thirty starts Wine has no font yet when the first window asks for one, and WPF then ends the program before any check began. Only that is tried again, and it is said.
for try in 1 2 3; do
  timeout "${LIMIT:-280}" wine /app/SshManager.Tests.exe "$@" > /tmp/out.txt 2> /tmp/all.txt; code=$?; grep -av 'libEGL\|shader cache' /tmp/all.txt > /tmp/bad.txt
  [ $code = 35 ] && [ $try != 3 ] && grep -aq 'FontFamily.get_FirstFontFamily' /tmp/out.txt /tmp/bad.txt && ! grep -aq '^Passed\|^FAILED\|^Saved' /tmp/out.txt || break
  echo "Wine had no font yet, so the checks start again."; wineserver -k
done
cat /tmp/out.txt; cat /tmp/bad.txt >&2; wineserver -k; exit $code
