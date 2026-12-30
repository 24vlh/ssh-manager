# Changelog

## 1.0.0-rc.1

The first release candidate. It isn't finished yet, so there is no download.

**Still missing before the release**

- The complete test in Windows 11, with real servers, real Git, two real Linux systems in WSL, a power cut and a locked PC.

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

On Linux: the engine, and every job of the window with real `ssh`, `sshd` and Git, with keys, accounts and servers that the tests make for themselves. The window with an invented PC runs in Wine, and every screen of it in both languages. What the complete test in Windows shows stands here before the release.

**What to know**

- The program is not signed, so Windows can warn at the first start. Compare the download with its list of digests.
- With neither the password nor the recovery code nobody opens a vault.
- A key file in a Linux works also while the vault is locked, and every program of that login can take it.
- A Linux without `systemd` can't use the vault. There `ssh.exe` works, the `ssh` of Windows.
- The `ssh` inside Git for Windows can't ask the app. Git itself works, because the app gives it the `ssh` of Windows.
- Not in this version: SSH certificates, keys on a hardware token, Windows Hello, and Pageant for the programs of PuTTY.
- Not tried yet: a person who works with a screen reader, and a window that moves between two real monitors.
