# Every script of this project reads this file first. It keeps this folder clean: builds and tests work in a copy of it.
# WORK          where the copy, the results and everything temporary lie. Without it that is .work in this folder, which Git leaves out
# DOTNET_ROOT   the folder of the .NET SDK that global.json names. Without it ~/.dotnet and the dotnet of your path are tried
# JSY_DESKTOP   a folder with other packages of JSY Desktop, to try them. Without it app/packages.py fetches the release that belongs to this version
# LIMIT         the memory that tests may use, 6G without it. 0 means no limit
project=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
export WORK=${WORK:-$project/.work}; copy=$WORK/source; mkdir -p "$copy"
# The number of JSY Desktop stands in the name of its package. The projects read it as the property JsyDesktop.
jsy=${JSY_DESKTOP:-}; jsy=${jsy%/}; another=()
if [ "$jsy" ]; then
  # The lock files name the digests of the release, so with other packages they are made again in the copy.
  JsyDesktop=$(basename "$(ls "$jsy"/JSY.Desktop.Wpf.*.nupkg 2>/dev/null | sort -V | tail -1)" .nupkg); export JsyDesktop=${JsyDesktop#JSY.Desktop.Wpf.}; another=(-p:RestoreForceEvaluate=true)
else
  JsyDesktop=$(sed -n 's|.*<JsyDesktop [^>]*>\(.*\)</JsyDesktop>.*|\1|p' "$project/Directory.Build.props"); export JsyDesktop; jsy=$WORK/jsy-desktop/$JsyDesktop
fi
LIMIT=${LIMIT:-6G}; limit=(); [ "$LIMIT" != 0 ] && systemctl --user is-system-running 2>/dev/null | grep -qE 'running|degraded' && limit=(systemd-run --user --scope -q -p "MemoryMax=$LIMIT" -p MemorySwapMax=0)

sdk=$(sed -n 's/.*"version": "\([^"]*\)".*/\1/p' "$project/global.json"); found=''
for folder in "${DOTNET_ROOT:-}" "$HOME/.dotnet" "$(dirname "$(readlink -f "$(command -v dotnet || echo /)")")"; do
  [ -d "$folder/sdk/$sdk" ] && { found=$folder; break; }
done
[ "$found" ] || { echo "The .NET SDK $sdk is missing. Get it from https://dotnet.microsoft.com/download/dotnet/10.0 and set DOTNET_ROOT to its folder." >&2; exit 1; }
export DOTNET_ROOT=$found PATH="$found:$PATH" DOTNET_CLI_HOME="$WORK/home" NUGET_PACKAGES="$WORK/packages" NUGET_HTTP_CACHE_PATH="$WORK/home/http" NUGET_SCRATCH="$WORK/tmp/nuget" TMPDIR="$WORK/tmp"
export DOTNET_NOLOGO=1 DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE=1 DOTNET_CLI_UI_LANGUAGE=en DOTNET_GENERATE_ASPNET_CERTIFICATE=false MSBUILDDISABLENODEREUSE=1
mkdir -p "$TMPDIR" "$WORK/home"
# No test may reach the keys of the person who works here.
unset SSH_AUTH_SOCK SSH_AGENT_PID GIT_SSH GIT_SSH_COMMAND

# All builds use the same folders, so the next one waits for the one before. A helper of the compiler lives on after a build, so it must not hold the lock.
alone() { exec 8>"$WORK/lock"; flock -n 8 || { echo "Waiting for another build or test of this project"; flock 8; }; }
dotnet() { command dotnet "$@" 8>&-; }

# The present source as a copy, with the packages of JSY Desktop beside it. Two builds can have the same name, so what was made with the one before goes when the digest is another one.
bring() {
  # A file that changed gets the present time, also when an older state comes back. The compiler looks at the time and would take the old build for a fresh one.
  alone; rsync -rlp --checksum --delete --exclude=/artifacts --include=/.github --include=/.gitignore --include=/.gitattributes --exclude='/.*' "$project/" "$copy/"
  [ "${JSY_DESKTOP:-}" ] || python3 -B "$project/app/packages.py" "$jsy" || exit 1
  [ "$JsyDesktop" ] || { echo "$jsy has no packages of JSY Desktop." >&2; exit 1; }
  local sums; sums=$(cd "$jsy" && sha256sum JSY.Desktop.{Wpf,Testing,Administrator}."$JsyDesktop".nupkg) || exit 1
  mkdir -p "$copy/artifacts/jsy"; [ "$sums" = "$(cat "$copy/artifacts/jsy/sha256.txt" 2>/dev/null)" ] && return
  rm -rf "$NUGET_PACKAGES"/jsy.desktop.* "$copy"/artifacts/{jsy,obj,bin}; mkdir -p "$copy/artifacts/jsy"
  cp "$jsy"/JSY.Desktop.{Wpf,Testing,Administrator}."$JsyDesktop".nupkg "$copy/artifacts/jsy/"; echo "$sums" > "$copy/artifacts/jsy/sha256.txt"
}
# The warnings and errors of a build, each one once.
build() { dotnet "$@" "${another[@]}" -nologo -v q --disable-build-servers 2>&1 | grep -E "error|warn" | sort -u | sed 's/\[[^][]*csproj\]//' | cut -c1-330 | head -"${LINES_SHOWN:-20}"; return "${PIPESTATUS[0]}"; }
