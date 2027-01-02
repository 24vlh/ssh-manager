#!/bin/bash
# SSH Manager and WSL Manager in one Linux: together.sh FOLDER_OF_WSL_MANAGER COMMIT [debian|ubuntu|centos…]
# Every run has a throwaway container without a network, that sees the built tests and the scripts of that commit, to read. The images are the ones of engine/ssh.sh of WSL Manager, which makes them.
. "$(dirname "${BASH_SOURCE[0]}")/../work.sh"
theirs=$(realpath -- "${1:?the folder of WSL Manager}") commit=${2:?a commit of it}; shift 2
[ $# -gt 0 ] || set -- debian ubuntu centos
bring; cd "$copy" || exit 1
build build engine/Tests -c Release || exit 1
# PODMAN_HOME is the home whose podman has the images, when the tests get another one.
podman() { HOME=${PODMAN_HOME:-$HOME} command podman "$@"; }
for system in "$@"; do podman image exists "localhost/wsl-manager-ssh-$system" || { echo "The image of $system is missing. engine/ssh.sh $system of WSL Manager makes it." >&2; exit 1; }; done
runs=$WORK/run/together-$$; mkdir -p "$runs/theirs"
trap 'podman rm -f -t 0 $(podman ps -aq --filter "label=ssh-manager-together=$$") > /dev/null 2>&1' EXIT
cp -r artifacts/bin/SshManager.Core.Tests/release "$runs/program"; exec 8>&-
for part in common ssh ssh-run; do git -C "$theirs" show "$commit:engine/src/Engine/Linux/$part.sh" > "$runs/theirs/$part.sh" || exit 1; done
chmod -R a+rX "$runs"

serve() { podman exec "$1" sh -c 'mkdir -p /run/sshd; for port in 2201 2202; do /usr/sbin/sshd -p $port -o PasswordAuthentication=no -o StrictModes=no -o AuthorizedKeysFile=/shared/listed -o PidFile=/run/$port.pid; done'; }
ready() { podman exec "$1" sh -c 'for i in $(seq 60); do [ -S /run/systemd/private ] && break; sleep 0.5; done; for i in $(seq 20); do [ -S /run/dbus/system_bus_socket ] && break; sleep 0.5; done; systemctl stop ssh.socket ssh sshd 2> /dev/null; loginctl enable-linger mira; for i in $(seq 60); do [ -S /run/user/$(id -u mira)/bus ] && exit 0; sleep 0.5; done; echo "systemd opened no session for the login"; systemctl status user@1000 --no-pager 2>&1 | tail -5; exit 1'; }
step() { # BOX STEP FIRST
  podman exec --user mira "$1" env HOME=/home/mira USER=mira DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1 SSHM_TOGETHER=/theirs SSHM_STEP="$2" SSHM_FIRST="$3" XDG_RUNTIME_DIR=/run/user/1000 timeout 300 /dotnet/dotnet /program/SshManager.Core.Tests.dll -noLogo -noColor -class SshManager.Tests.TogetherTests > "$runs/$4-$2.txt" 2>&1
  local code=$?
  # One test of the class runs in each step, and the others are skipped. None at all proves nothing.
  if [ $code = 0 ] && grep -q 'Total: 4, Errors: 0, Failed: 0, Skipped: 3' "$runs/$4-$2.txt"; then echo "ok     $4, step $2"; else echo "FAULT  $4, step $2"; grep -avE '^\s*$|SKIP|Only engine|MethodBaseInvoker|InvokeMethod' "$runs/$4-$2.txt" | head -30; return 1; fi
}
one() { # SYSTEM WAY: plain, ours or theirs for who comes first
  local system=$1 way=$2 box how=(--systemd=always) main=(/sbin/init)
  [ "$way" = plain ] && how=(--init) main=(sleep infinity)
  box=$(podman run -d --label "ssh-manager-together=$$" --network none "${how[@]}" -v "$runs/program:/program:ro" -v "$runs/theirs:/theirs:ro" -v "$DOTNET_ROOT:/dotnet:ro" "localhost/wsl-manager-ssh-$system" "${main[@]}") || return 1
  podman exec "$box" sh -c 'ssh-keygen -A > /dev/null; old=$(id -nu 1000 2> /dev/null) && userdel "$old"; useradd -m -u 1000 -s /bin/bash mira; useradd -m deploy; usermod -p "*" deploy; mkdir -p /shared ~mira/.ssh; : > /shared/listed; chown mira /shared/listed
    printf "Host mine\n  HostName 192.0.2.9\n" > ~mira/.ssh/config; for port in 2201 2202; do sed "s/^/[127.0.0.1]:$port /" /etc/ssh/ssh_host_*_key.pub; done > ~mira/.ssh/known_hosts; chmod 700 ~mira/.ssh; chown -R mira: ~mira' || return 1
  if [ "$way" = plain ]; then serve "$box"; step "$box" plain "" "$system-plain"; return; fi
  ready "$box" || return 1; serve "$box"
  step "$box" 1 "$way" "$system-$way" || return 1
  podman restart -t 5 "$box" > /dev/null; ready "$box" || return 1; serve "$box"
  step "$box" 2 "$way" "$system-$way" && step "$box" 3 "$way" "$system-$way"
}
code=0 pids=()
# One system after the other. The systemd of each container takes from what this account may watch at once.
for system in "$@"; do for way in plain ours theirs; do one "$system" "$way" > "$runs/$system-$way.log" 2>&1 & pids+=($!); done
for pid in "${pids[@]}"; do wait "$pid" || code=1; done; pids=(); done
cat "$runs"/*.log; exit $code
