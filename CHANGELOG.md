# Changelog

## 1.0.0-rc.1

The first release candidate. Every function is in it.

**What it is**

- An app for Windows 11 that keeps SSH keys in one encrypted file, the vault. While it is open, `ssh` and Git use the keys, in Windows and in a Linux on this PC. When it is locked, they open nothing.
- A server by its name, its address or a whole `ssh` line. The key gets there with the password of the server, typed once.
- GitHub, GitLab, Bitbucket, Codeberg and a Git server of your own, another account for a folder, and signed commits.
- A page for key files that needs no vault: open, check, compare, make, repair and delete them, for the account in Windows, any folder and each login of a Linux. It also tests whether a login gets onto a server.
- For a Linux the choice between the vault, which leaves no key there, and key files that `ssh` opens each time or once until this Linux stops.
- The vault locks with Windows, when the PC sleeps and after 30 minutes. Both can be changed.
- Backups that are opened once before they count, a test for each of them, single keys and servers back out of any of them, and a recovery code on paper.
- A list of every program that asked for a key, and what it got.
- `App\sshm.exe`, the same vault on a command line.
- One folder that you can carry along, with everything that the app writes about itself in `Data`. For PCs with an Intel or AMD processor and for those with ARM.
- English and Romanian, light, dark and high contrast, larger text, and everything with the keyboard.

**How it was tested**

- In Windows 11, the delivered program for Intel and AMD with real `ssh`, `sshd` and Git: a new vault, the keys and servers that already lay there, a server that asks for a password, a Git server with signed commits, two Linux systems in WSL with keys from the vault and as files, key files without a vault, a backup and its use on another PC, an unprotected stick, five minutes without a person, a locked PC, a second Windows account, the way back to the settings of before, and one power cut while saving.
- On Windows Server for both processors: the engine, the checks of the window, and starting the delivered program.
- On Linux: the engine, and every job of the window with real `ssh`, `sshd` and Git. The window runs in Wine at every width and in both languages.
- Every key, account and server in these tests was made by the tests.

**What to know**

- The program is not signed, so Windows can warn at the first start. Compare the download with its list of digests.
- With neither the password nor the recovery code nobody opens a vault.
- A key file in a Linux works also while the vault is locked, and every program of that login can take it.
- A Linux without `systemd` can't use the vault. There `ssh.exe` works, the `ssh` of Windows.
- The `ssh` inside Git for Windows can't ask the app. Git itself works, because the app gives it the `ssh` of Windows.
- Not in this version: SSH certificates, keys on a hardware token, Windows Hello, and Pageant for the programs of PuTTY.
- Once in about 1,440 starts the window came up with plain grey buttons and another font. Everything worked. Quit it in the menu beside the clock and start it again. The cause is not known yet.
- While the app writes the configuration of `ssh`, for less than a millisecond, an `ssh` that starts at that moment can end with an error. Start it again.
- A server and a Git site can have the same address, for example on two ports. The address alone then means the server. For Git take the name of the site from the list, such as `git clone git@ADDRESS-2:NAME/PROJECT.git`. The command that the app shows there still has the address.
- When a vault is opened whose keys work nowhere on this PC yet, the page that offers it can come some seconds late and closes a panel that you opened meanwhile. Nothing is lost.
- Not tried yet: the version for ARM in Windows 11, a person who works with a screen reader, a window that moves between two real monitors, and a Linux that begins without `systemd`. A server behind another one, another Git account for a folder, moving the folder and the recovery code on paper were tried on Linux and in Wine only.
