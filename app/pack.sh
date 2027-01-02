#!/bin/bash
# Packs the last build for a person: pack.sh FOLDER [win-x64|win-arm64] [LABEL]. The label stands in the name of the archive only. Without one it is the version with the number of the build.
# The archive holds one folder "ssh-manager": the program at the top, App with everything that it needs and the licences of all parts, and an empty Data. JSY Desktop builds this layout.
# The same build gives the same archive on the same computer. Another version of zlib packs the same files a little tighter or looser. SHA256SUMS-RUNTIME.txt lies beside it.
# A package with the version as its name is for other people, so it needs the released JSY Desktop. With another one give it a label, such as 1.0.0-rc.1-preview.
. "$(dirname "${BASH_SOURCE[0]}")/../work.sh"; set -e
[ $# -ge 1 ] || { sed -n '2,3s/^# //p' "${BASH_SOURCE[0]}"; exit 2; }
runtime=${2:-win-x64}
say() { sed -n "s|.*<$1>\(.*\)</$1>.*|\1|p" "$project/Directory.Build.props"; }
version=$(say Version); own=$version.build.$(say PackedBuild); label=${3:-$own}
[ -d "$copy/artifacts/app/$runtime" ] || { echo "There is no build for $runtime. Run app/build.sh $runtime first." >&2; exit 1; }
if [ "$label" = "$own" ]; then
  grep -q "SSH-Manager-$own-$runtime.zip" "$project/README.md" || { echo "The README names another archive than SSH-Manager-$own-$runtime.zip." >&2; exit 1; }
  python3 -B "$project/app/packages.py" --is "$copy/artifacts/jsy/sha256.txt" || { echo "This build has another JSY Desktop than Directory.Build.props and app/packages.py name. Build without JSY_DESKTOP, or give a label." >&2; exit 1; }
fi
python3 -B - "$copy" "$NUGET_PACKAGES" "$(realpath -m "$1")" "$label" "$version" "$runtime" "$project" "$HOME" <<'PY'
import hashlib, json, sys, zipfile
from pathlib import Path
copy, packages, folder, label, version, runtime = Path(sys.argv[1]), Path(sys.argv[2]), Path(sys.argv[3]), *sys.argv[4:7]
build, program, top = copy / "artifacts/app" / runtime, "SSH Manager", "ssh-manager"
there = sorted(entry.name for entry in build.iterdir())
if there != ["App", "Data", program + ".exe"]: sys.exit("The build has to hold App, Data and the program. It has " + ", ".join(there) + ".")
if any((build / "Data").iterdir()): sys.exit("Data is not empty in the build")
names = sorted(file.relative_to(build).as_posix() for file in build.rglob("*") if file.is_file())
for needed in ("App/ssh-link.exe", "App/starter.exe", "App/sshm.exe"):
    if needed not in names: sys.exit(f"{needed} is missing in the build")
# The parts of both programs, from the lists that .NET made for them, and .NET itself by the names of its folders.
used = {}
for made in (f"SshManager.Program/release_{runtime}/{program}", f"sshm/release_{runtime}/sshm"):
    for library in json.loads((copy / f"artifacts/obj/{made}.deps.json").read_text())["libraries"]:
        name, _, number = library.partition("/"); used[name.lower()] = number
for part in ("Microsoft.NETCore.App", "Microsoft.WindowsDesktop.App"):
    number, = (entry.name for entry in (build / "App/runtime/shared" / part).iterdir()); used[f"{part}.runtime".lower()] = number
if any("test" in part for part in used) or any("Testing" in name or "Tests" in name for name in names): sys.exit("A part of the tests is in the program")
# Each part with its licence, from exactly the packages of this build. An empty one has the licence of a part that is named. A new part stops here until somebody names its licence.
NET = {}
LICENCES = {"ssh manager": {"SSH Manager": copy / "LICENSE"}, "sshmanager.window": {}, "sshmanager.window.reference": {}, "sshmanager.desk": {}, "sshmanager.core": {}, "sshm": {},
            "jsy.desktop.wpf": {"JSY Desktop": "LICENSE", "IBM Plex": "OFL.txt"}, "jsy.desktop.administrator": {},
            "bouncycastle.cryptography": {"Bouncy Castle": "LICENSE.md"}, "ssh.net": {"SSH.NET": copy / "app/SshManager/Licences/SSH.NET.txt"},
            "microsoft.netcore.app.runtime": {".NET": "LICENSE.TXT", ".NET notices": "THIRD-PARTY-NOTICES.TXT"}, "microsoft.windowsdesktop.app.runtime": {"WPF": "LICENSE"},
            "system.security.cryptography.pkcs": NET, "microsoft.extensions.logging.abstractions": NET, "microsoft.extensions.dependencyinjection.abstractions": NET}
strange = sorted(set(used) - set(LICENCES))
if strange: sys.exit("Nobody has named the licence of: " + ", ".join(strange))
def text(package, file):
    if isinstance(file, Path): return file.read_bytes()
    return (packages / (f"{package}.{runtime}" if package.endswith(".runtime") else package) / used[package] / file).read_bytes()
licences = {title: text(package, file) for package, texts in LICENCES.items() if package in used for title, file in texts.items()}
# What a person gets says its version, and nothing of the computer on which it was built.
main = (build / (program + ".exe")).read_bytes()
if (version + "\0").encode("utf-16le") not in main: sys.exit(f"The program is not {version}. Build it again.")
for name in names:
    data = (build / name).read_bytes(); plain = data.replace(b"\0", b"")
    for trace in {str(copy), sys.argv[7], sys.argv[8]}:
        if trace.encode() in data or trace.encode() in plain: sys.exit(f"{name} names the folder {trace}")
folder.mkdir(parents=True, exist_ok=True)
archive = folder / f"SSH-Manager-{label}-{runtime}.zip"; size = 0; when = (2026, 12, 30, 0, 0, 0)
with zipfile.ZipFile(archive, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as package:
    # Each file has the same date, and nothing else in the archive changes from build to build.
    for name, data in [*((name, (build / name).read_bytes()) for name in names), *((f"App/Licences/{title}.txt", text) for title, text in sorted(licences.items()))]:
        package.writestr(zipfile.ZipInfo(f"{top}/{name}", when), data, zipfile.ZIP_DEFLATED); size += len(data)
    empty = zipfile.ZipInfo(f"{top}/Data/", when); empty.external_attr = 0o40755 << 16 | 0x10; package.writestr(empty, b"")
digest = hashlib.sha256(archive.read_bytes()).hexdigest()
(folder / f"SHA256SUMS-{runtime}.txt").write_text(f"{digest}  {archive.name}\n")
print(f"{digest}  {archive.name}, {archive.stat().st_size / 1e6:.0f} MB, {size / 1e6:.0f} MB unpacked, {len(names)} files and {len(licences)} licences")
PY
