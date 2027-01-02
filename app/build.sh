#!/bin/bash
# Build the program as a person gets it into WORK/source/artifacts/app, for one kind of processor: build.sh [win-x64|win-arm64]. Without a word it is win-x64.
# LOCK=1 writes the lock files of the packages anew, after a package has got another version.
. "$(dirname "${BASH_SOURCE[0]}")/../work.sh"; set -e
runtime=${1:-win-x64}; bring; cd "$copy"
python3 -B app/words.py
if [ "${LOCK:-}" ]; then
  dotnet restore SshManager.slnx --force-evaluate --disable-build-servers -v q
  for file in $(find app engine -name packages.lock.json); do cp "$file" "$project/$file"; done
fi
rm -rf "artifacts/app.new/$runtime"
build publish app/Program -c Release -r "$runtime" -o "artifacts/app.new/$runtime"
# The command line lies in App, beside the .NET that both use.
build publish engine/CommandLine -c Release -r "$runtime" -o "artifacts/app.new/sshm-$runtime"
cp "artifacts/app.new/sshm-$runtime/sshm.exe" "artifacts/app.new/$runtime/App/"; rm -rf "artifacts/app.new/sshm-$runtime"
rm -rf "artifacts/app/$runtime"; mkdir -p artifacts/app; mv "artifacts/app.new/$runtime" "artifacts/app/$runtime"
echo "built with JSY Desktop $JsyDesktop $(head -1 artifacts/jsy/sha256.txt | cut -c1-16)"; (cd "artifacts/app/$runtime"; sha256sum "SSH Manager.exe" App/ssh-link.exe App/starter.exe App/sshm.exe)
