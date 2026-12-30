#!/bin/bash
# Start the checks inside the container. A run that hangs ends after LIMIT seconds.
rm -f /tmp/.X9-lock
# A program that falls over ends at once. Without this the debugger of Wine waits for somebody until LIMIT.
export WINEDLLOVERRIDES="$WINEDLLOVERRIDES;winedbg.exe=d"
Xvfb :9 -screen 0 1600x1000x24 -nolisten tcp >/dev/null 2>&1 &
# On a busy computer the screen needs longer. Without it every window ends with the words "Success.", which look like a fault of the app.
for _ in $(seq 600); do [ -e /tmp/.X11-unix/X9 ] && break; sleep 0.1; done
[ -e /tmp/.X11-unix/X9 ] || { echo "The screen for Wine did not start within a minute."; exit 9; }
# Wine goes on starting its desktop and its fonts after a program has begun, and on a busy computer WPF then finds none of them and ends. So one window has to stand there with its letters first, and Wine keeps running from then on. Only this is tried again, never a check.
wineserver -p
ready=1
for try in $(seq 10); do timeout 90 wine /app/SshManager.Tests.exe ready > /tmp/ready.txt 2>&1; ready=$?; [ $ready = 0 ] && break; done
[ $ready = 0 ] || { echo "No window stood in Wine after $try tries. No check began."; cat /tmp/ready.txt; wineserver -k; exit 9; }
[ $try = 1 ] || echo "Wine was ready at try $try."
timeout "${LIMIT:-280}" wine /app/SshManager.Tests.exe "$@" > /tmp/out.txt 2> /tmp/all.txt; code=$?; grep -av 'libEGL\|shader cache' /tmp/all.txt > /tmp/bad.txt
cat /tmp/out.txt; cat /tmp/bad.txt >&2; wineserver -k; exit $code
