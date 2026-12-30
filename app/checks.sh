#!/bin/bash
# Builds the tests for a Windows computer: checks.sh FOLDER [win-x64|win-arm64]. FOLDER/engine needs the .NET that global.json names, FOLDER/window brings its own.
# In Windows: dotnet engine/SshManager.Core.Tests.dll with SSHM_PROGRAM=the sshm.exe of the program, and window/SshManager.Tests.exe. Run them only on a computer that is there for tests. The window presses with the real pointer.
. "$(dirname "${BASH_SOURCE[0]}")/../work.sh"; set -e
[ $# -ge 1 ] || { sed -n '2,3s/^# //p' "${BASH_SOURCE[0]}"; exit 2; }
folder=$(realpath -m "$1") runtime=${2:-win-x64}; bring; cd "$copy"
rm -rf "$folder/engine" "$folder/window"; mkdir -p "$folder"
build publish engine/Tests -c Release -r "$runtime" --self-contained false -o "$folder/engine"
build publish app/SshManager.Tests -c Release -r "$runtime" -o "$folder/window"
echo "The tests for $runtime lie in $folder"
