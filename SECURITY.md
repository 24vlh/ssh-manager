# Security

Report a weakness privately with [Report a vulnerability](https://github.com/24vlh/ssh-manager/security/advisories/new), not in a public issue. Say which version you use, what somebody could do and the steps that show it. Make a new vault and new keys for the example. Never send a real key, a password, a recovery code or your vault.

The newest version gets the correction. SSH Manager never looks for updates by itself, so watch the [releases](https://github.com/24vlh/ssh-manager/releases).

These parts deserve the closest look: the format of the vault in [engine/FORMAT.md](engine/FORMAT.md), the rules that decide which signature the agent gives (`engine/Core/Agent`), the pipe that takes the requests, `ssh-link.exe`, the scripts that run in a Linux, and everything that writes into the settings of `ssh` and Git.

**What the app cannot protect.** A program that runs in your Windows account while the vault is open can ask for a login as you do, and can read what you type. An administrator of this PC can read the memory of every program. A key file outside the vault, also one that you put into a Linux, belongs to every program that can read it. [Architecture.md](Architecture.md) names all limits.
