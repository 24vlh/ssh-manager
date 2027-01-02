# SSH Manager

SSH Manager keeps your SSH keys in one encrypted file, the vault, and lets `ssh`, Git and Linux on this PC use them. You open the vault once with its password. After that a login or a signed commit works by itself, and no key lies on the PC for other programs to read. When the vault is locked, its keys open nothing.

**This version is 1.0.0-rc.1, a release candidate.** Every function is in it, in English and Romanian. The [changelog](CHANGELOG.md) says how it was tested and what was not tried yet.

## Open the app

You need Windows 11, on a PC with an Intel or AMD processor or on one with ARM.

1. Download the ZIP for your processor and its list of digests from [GitHub Releases](https://github.com/24vlh/ssh-manager/releases). For Intel and AMD these are `SSH-Manager-1.0.0-rc.1.build.1-win-x64.zip` and `SHA256SUMS-win-x64.txt`, for ARM `SSH-Manager-1.0.0-rc.1.build.1-win-arm64.zip` and `SHA256SUMS-win-arm64.txt`.
2. In PowerShell, run `Get-FileHash .\SSH-Manager-1.0.0-rc.1.build.1-win-x64.zip` and compare the result with the line in the list.
3. Extract the ZIP and open **SSH Manager.exe** in the folder `ssh-manager`.
4. Choose **Create a vault** and a password of at least 12 characters. Then take in the keys that lie on this PC, or make a new one.
5. On the page **Vault**, choose a place for backups on another drive and make a recovery code on paper.

Nobody can reset the password. With neither the password nor the paper the vault stays closed, for us too.

Nothing is installed, and .NET is included. The program is not signed, so Windows may ask once whether to open it. It needs no administrator, no account and no service.

## What you can do

| To do this | Choose |
| --- | --- |
| Get onto a server | Type its name, its address or a whole `ssh` line into the first page. A terminal opens. At the first visit you confirm the key of the server, and its password puts your key there |
| Pull and push without a password | **Add**, then **GitHub or another Git site**. GitLab, Bitbucket, Codeberg and a server of your own work too. A folder can have another account |
| Sign your commits | **Settings**, **Sign my commits** |
| Keep a way open through a server: to a database behind it, for a site of yours, or for the browser | **Add**, **A tunnel…**. It runs in a Linux |
| Work in a Linux on this PC | **Settings** has a switch for each Linux. No key lies in it |
| See what a key file is, check it, compare it with another one | **On this PC**. It works before there is a vault |
| Make a key as a file, repair one that `ssh` refuses, delete one | **On this PC**, for your account in Windows, any folder, or a login of a Linux |
| Test whether a login of this PC or of a Linux gets onto a server | **On this PC**, **Test access…** |
| Delete the key files that lie open on this PC | The notice on the page **Keys**, once a backup has the keys |
| Get a key back as a file | **Get it as a file…** in its menu. You get the original, byte for byte, or one for PuTTY |
| Bring back a key or a server that you removed | **Vault**, **Bring something back…** |
| See who used your keys, where and when | **Vault**, **Who used your keys** |
| Move to another PC, or use one vault on two | Open the vault or a backup there with the same password |

When you close the window, the app stays beside the clock and your keys go on working. **Quit** in the menu there ends it. **F1** opens the help. The app speaks English and Romanian and takes the language of your Windows when it is one of them. **Settings** changes it.

**A key file in a Linux.** The switch in **Settings** is the better way, because then no key lies in the Linux. Whoever wants files there chooses it for one login: `ssh` asks for the passphrase each time, or once, and the key stays open for a time that they choose. On the page **On this PC** a key can also be opened and closed there, or open by itself at every start of the Linux; then its passphrase lies there too, encrypted. Such a key also works while your vault is locked, and every program of that login can take the file.

## What protects your keys

- **The vault is encrypted** with AES-256-GCM, and its password goes through Argon2id. [engine/FORMAT.md](engine/FORMAT.md) describes the file well enough to write another program that opens it.
- **A key works without a question only for its own server and login.** Everything else asks, and **Deny** is always the safe answer.
- **The vault locks by itself** when Windows locks, when the PC sleeps and after 30 minutes without you. You can change both in **Settings**.
- **When a server shows another key than before,** nothing is sent to it.
- **Nothing secret leaves the vault without its password,** also while it is open. A private key goes to a drive that can't protect it only after a warning.
- **Every save is read back** before it counts, and every backup is opened once to check it.

It can't protect you from a program that runs in your own Windows account while the vault is open, or from an administrator of this PC. A copy of a key file somewhere else opens your servers too. [Architecture.md](Architecture.md) says how each danger is met and where the limits are.

## Where it keeps things

```text
ssh-manager/
  SSH Manager.exe
  App/      every other file of the app
  Data/     your settings, names and public keys, which key was used when, a log. Nothing secret
```

The vault and its backups lie where you choose. To move the app, quit it, move the whole folder and open it once at its new place. For a newer version, quit it, delete `App` and `SSH Manager.exe` and put the new ones in their place. `Data` stays.

So that `ssh` and Git find your keys, the app also writes this, each part only while its switch in **Settings** is on:

| Where | What |
| --- | --- |
| `.ssh\config` in your profile | One line at the top |
| `.ssh\jsy-ssh-manager` in your profile | Names, addresses and public keys. No private key |
| The settings of Git for your account | How Git logs in and signs |
| The programs that start with Windows | SSH Manager, with **Be ready when I sign in to Windows**. When it lies on a drive that can be away, a small program in your profile waits for that drive and starts it |
| A Linux that you connected | The same line and folder for `ssh`, one line in `~/.gitconfig`, and two small files in `~/.config/systemd/user`. Tunnels have one more there, and their list, `~/.ssh/jsy-linux/tunnels`, is the one of WSL Manager too |

**Settings**, **What these switches change** shows every file. Each switch takes back what it wrote and leaves everything of yours as it was. Turn all of them off before you delete the folder of the app.

The app never looks for updates by itself and sends nothing. It talks only to the servers and Git sites that you visit with it.

## On a command line

`App\sshm.exe` uses the same vault without a window, for scripts and trials. Without a word behind it, it lists its commands. It speaks English.

## Build

On Linux, also in WSL, with the .NET SDK that `global.json` names, Python 3 and `rsync`.

```sh
bash app/build.sh
bash app/pack.sh artifacts/release
```

The first command fetches the packages of [JSY Desktop](https://github.com/24vlh/jsy-desktop), checks them and builds the app. The second one puts the ZIP and its digest in `artifacts/release`. For ARM write `win-arm64` behind both. Both work in a copy, `.work`, so the source stays clean. `WORK` names another folder for it.

| Folder | What is in it |
| --- | --- |
| `app/Program` | What a person starts |
| `app/SshManager` | The window and its help |
| `app/Desk` | Every job of the window, without drawing anything |
| `engine/Core` | Vault, keys, key files, agent, logins, and what is written for `ssh`, Git and Linux |
| `engine/Link` | `ssh-link.exe`, a small program between Git or a Linux and the app |
| `engine/Starter` | A small program that waits for the drive of the app when Windows starts |
| `engine/CommandLine` | `sshm.exe` |
| `app/SshManager.Tests`, `app/Desk.Tests`, `engine/Tests` | The tests. `engine/together.sh` tries SSH Manager and WSL Manager in one throwaway Linux |
| `app/wine` | Where the window is tested without Windows |

[TESTING.md](TESTING.md) says how to test it.

## Questions, problems and the licence

Something doesn't work, or you miss something? [Open an issue](https://github.com/24vlh/ssh-manager/issues) with the version and the steps. Never send a key, a password or a vault. Report a weakness in the security privately, as [SECURITY.md](SECURITY.md) says.

SSH Manager has the [MIT License](LICENSE). The licences of its parts are in `App/Licences` and in the app under **Settings**.
