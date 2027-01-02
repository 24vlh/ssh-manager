# How SSH Manager protects your keys

This page is for people who review or change SSH Manager. It says what the program promises, how each danger is met in the code, and what it can't do.

## The idea

SSH Manager is the SSH agent of your account. `ssh`, Git and Linux ask it for a signature, and it answers from the open vault. No key is loaded anywhere, no service is switched on and no administrator is asked.

Key files outside the vault are a second, smaller part. The page **On this PC** opens, checks, compares, makes, repairs and deletes them, also when nobody has a vault. A person who wants a key file in a Linux can have it there, and the window says what that means.

## Promises

1. Every key file comes back byte for byte, on any PC, with the vault file and its password alone.
2. While the vault is open, a key works without a question only for the login and server that it belongs to. Everything else asks. When the vault is locked, no key can be used for a new login or signature. Connections that are open stay open.
3. Every request is written down, also a refused one.
4. Once a backup lies on another drive, no single fault loses a key. Until then the program says that it is missing.

These promises hold for keys in the vault. A key file on a drive or in a Linux belongs to every program that can read it.

## Limits

- A program that runs in your Windows account while the vault is open can ask for a login as you do, read what you type and imitate a window. The guards below make this visible and harder, not impossible.
- Every Linux on this PC can start Windows programs in your name, connected or not. A connected one counts as one program, and its administrator can use the connection.
- An administrator of this PC can read the memory of every program.
- With neither the password nor the recovery code nobody opens the vault.
- A weak password doesn't protect a vault that somebody has copied.
- The list of uses needs the open vault. What was refused while it was locked waits in memory, and it is lost when the program ends before the next unlock.
- Keys that you gave to the agent of Windows before stay there and go on working while the vault is locked. **On this PC** names them, and takes out those that are in your vault when you press the button.
- When the program runs as administrator, Windows lets nobody drop a file into its window, and a terminal that opens from it has the same rights. The first page says so.
- A key file in a Linux works also while the vault is locked. With the way **ssh asks once** its key stays in the memory of that Linux until it stops.

## Parts

| Part | Its work |
| --- | --- |
| `engine/Core` | Vault, keys, key files, agent, logins, backups, and what is written for `ssh`, Git and Linux. It knows no window |
| `engine/Link` | `ssh-link.exe`. It carries bytes between a Linux and the agent, and lets Git sign through it. It holds no secret. When the app is closed it starts it first, and Git in Windows reaches ssh through it for that reason. The file `start` beside it names the app and is missing when the person doesn't want this. It uses the .NET Framework of Windows, because it starts at every login from Linux and has to be there at once |
| `engine/Starter` | `starter.exe`. Windows starts it at the sign-in in place of the app while the app lies on a drive that can be away. It waits for that same drive, starts the app and ends. It holds no secret |
| `engine/CommandLine` | `sshm.exe`. The vault on a command line, with the same guards for its memory. Whoever starts it types the password there |
| `app/Desk` | Every job of the window. It owns the open vault and does one change after the other. Work in a Linux has a turn of its own, so nothing waits for one that doesn't answer. It draws nothing, so its tests do whole jobs with real programs |
| `app/SshManager` | The window, made of parts of JSY Desktop, and what only Windows can tell |
| `app/Program` | What a person starts. It closes the memory to other programs before anything else |

## The vault file

[engine/FORMAT.md](engine/FORMAT.md) describes it.

| Danger | Guard |
| --- | --- |
| Somebody guesses the password of a stolen file | Argon2id with 64 MB and at least 3 rounds, measured on the PC to about one second. At least 12 characters. Common ones are refused |
| A changed file asks for weak or huge settings | Only a fixed range is accepted, before any work |
| Two saves use the same nonce, for example on two PCs | Each save has a key of its own, made from a new random salt |
| A file was changed or cut off | Nothing is shown before the whole file is authenticated |
| One file opens with two keys and shows different content | A check value has to fit first |
| Somebody learned the password | A new password always makes a new vault key, encrypts everything again and ends the recovery code. The program names the backups that still open with the old one |
| A newer version made the file | It is refused with these words. Unknown fields are kept |
| An older version works on a vault with things that it doesn't know | It keeps unknown fields, but it would throw away the files that they name. A vault with several files of one key, with a locked key or with a rule of its own for a server has the next version number, and the older program refuses it |
| A vault of version 4 is opened | It is read and never changed. Its bytes are authenticated before anything is shown. It becomes a new vault with Argon2id, and an old password that is easily guessed can't be kept. It knew only the fingerprints of servers, so each of them is compared once |

Without the password a file shows that it is a vault, its random ID, its size, and number and day of its recovery code.

## Saving, two PCs and backups

A save writes a new file beside the vault, reads it back past the memory of Windows, authenticates it and only then puts it in place. The one before stays as `.previous`. Whatever was saved meanwhile by another PC or a cloud program becomes part of it.

| Danger | Guard |
| --- | --- |
| The program or the PC stops in the middle | At every moment a whole vault lies there. A change counts when it is in place. What opened the vault before opens it until then, and whoever types the new password too early reads why |
| A stick is pulled right after the new vault took its place | The change counts, and the program says so. It looks at the file every few seconds and says when it is gone |
| Two PCs change the vault | Each state of an entry has a random ID and names the states it replaces. Two that don't know each other both stay, and the person chooses. Clocks decide nothing |
| A cloud program makes a second file | It is noticed beside the vault and can be put together with it. A copy that opens with another password can't be judged. **Bring something back** opens it |
| The vault disappears or breaks while it is open | It is said at once, because the program may hold the last whole copy. The keys go on working, and it can be saved again |
| The password changed on another PC | The vault locks here and says why |
| Somebody puts another vault in its place | Only a file with the same vault key is taken over. The ID alone proves nothing |
| Backups of one afternoon push out the last good one | Of the automatic ones the last 10 stay, one a day for 7 days and one a month for 12 months. One that a person made stays |
| A backup can't be opened when it is needed | Each one is read back and authenticated before it counts |
| A backup is opened, and somebody goes on working in it | From then on it is the vault, and it never counts as its own backup, whatever way leads to its folder. The next backup is a new file |
| Another program holds the copy that still opens with the old password | The new password counts at once. The copy goes as soon as it is free, at the latest after the next opening |
| A backup lies on the drive of the vault | The program says so. Two partitions of one disk look like two drives |

## Secrets in memory

| Danger | Guard |
| --- | --- |
| Another program of the account reads the memory | The process refuses it. .NET opens a door for debuggers before the first line of a program, so the program starts itself once more with this door closed and without foreign settings of .NET |
| Memory reaches the page file | Keys stay encrypted in memory, and the vault key lies under the protection of Windows. One key is opened for one signature and then cleared |
| .NET text can't be cleared | Passwords go from the field into bytes that are cleared. Some libraries and one way to log in need text for a moment |
| The person goes away | From the first start on the vault locks when Windows locks, when the PC sleeps, and after 30 minutes without the person. **Settings** offers 5, 10, 15, 30 and 60 minutes or never, and a switch for the lock of Windows. The hours in which the PC slept count. While Windows is locked, no request is answered, whatever the switch says |
| The window is closed, and the person thinks that the program has ended | It stays as a sign beside the clock, and the menu there locks the vault or ends the program |
| Windows is locked while the password is still being checked | The vault stays locked |
| The drive of the vault doesn't answer while somebody locks | Locking never waits for it. From that moment on nothing can be read, and the key is cleared when the look that hangs has ended |
| The lock comes in the middle of a change | The change comes to its end or doesn't begin, and the words after it are true. What belongs together is saved at once. A question that needs the open vault closes |
| The key is cleared while something else reads it | Whoever asks for the key gets the whole one or an error. A vault under half a key would be lost |
| Something of the vault stays open somewhere | A lock closes the panels of every page and ends every question. Key files that were found and backups that were opened go with their list, or with the lock |
| The list of uses tells where somebody works | Each PC has its own, one file for each vault, encrypted with a key that lies in the vault |
| The clipboard keeps a secret | A secret is left out of the history and the cloud, and goes after 30 seconds |
| A screen is shared | Recovery code and passphrases are left out of pictures of the screen |
| A paper with a mistake | The last character of each group checks it. A code counts only once a group was read back from the paper |
| A secret that nobody knows of | The program makes no password, passphrase or account by itself |

## The agent

It listens on a pipe with a new random name at each start and writes this name into the configuration of `ssh`. The pipe of Windows' own agent is never taken.

| Danger | Guard |
| --- | --- |
| Another account, the network or a program in a sandbox opens the pipe | Only this account may. `ssh-link` looks at the owner of the pipe before it sends anything |
| A program wants something else signed | Only two shapes are signed: a login of SSH and a signature for Git. SHA-1 is refused |
| A program lies about the server | `ssh` hands over the proof of the server for this session. The agent checks it and compares the key with the vault |
| A program names no server | It asks, each time |
| A server uses the agent that was handed on to it | Refused, except where the person allowed it. Then it asks each time |
| One server needs more care than the others of a key | A server can have a rule of its own, and it counts there in place of the one of the key. Whoever changes the rule of the key reads which servers differ |
| Nobody is there when Git or a Linux asks | `ssh-link` starts the app, and the app asks for the password. What it starts is the program that the app itself wrote down, at its full path. An `ssh` that somebody types in a terminal starts nothing |
| An old `ssh` hands the agent on and doesn't say so | Before 8.9 every use asks |
| A script signs commits unseen | The first signature with each key in each place asks after every unlock |
| A yes reaches further than its question | **Allow until I lock** counts for one key at one server for one program, or for signatures with one key in one place. It ends with the lock, also when the answer comes later |
| A library lies beside the program that Windows would load first | Everything comes from the folder of Windows. The one library of WPF that needs a file from beside the program is loaded by its full path |
| A program in a Linux stays connected after that Linux was switched off | Every message looks again whether it is on. The connection ends, and a yes to an open question comes too late |
| Windows refuses the next connection for a moment | The program tries again until it gets one |
| A question stays when nobody waits for it any more | It closes when the program has given up. Only one with a password field stays, because the rest of the password would go into another window |
| The drive is full while a key is used | The login goes on. When and where the key was used waits in memory, and the first page says so. A choice in **Settings** is refused then |
| The question comes while somebody types | **Deny** has the keyboard. After 90 seconds without an answer it counts |
| A program asks again and again | After a no the same request is refused for ten minutes, and the first page says so |

## Key files outside the vault

These jobs work without a vault. The passphrase of a file opens it for one job and is not kept.

| Danger | Guard |
| --- | --- |
| A private key goes to a drive that can't protect it, such as a stick with FAT32 | Before the file is written, the window says that everybody who has the drive can read it, and asks. A Linux and a folder of this PC get rights for this account alone |
| A new file takes the place of another one | A name that is taken is never written over, unless the file is the same |
| A chosen folder leads out of itself or never ends | Links are not followed, and more than 50,000 files are refused. Files that are no key are counted and never shown. Nothing enters the vault before a yes |
| A key goes into another vault | That needs the passwords of both vaults. A backup is refused, because it has to stay as it is. What the other vault has already is not doubled |
| Somebody deletes the only copy of a key | Before that, the window says whether the vault has the same key and offers to take it in. It names the servers and the settings of Git that use the file |
| The deletion stops in the middle | The private file goes first. What may stay is a public half, which opens nothing, and the window says so |
| `ssh` refuses a file | The window says why. **Repair it** sets rights, line ends and the public half, and never changes the key. A public half of another key keeps its content under another name |
| A file is a link | It is shown and never changed |
| A key lies in the agent of Windows too | It comes out only when the vault has the same key |
| A test of a login changes something | It logs in once and leaves again. It trusts no new server key, asks for no password and writes nothing |

## What is written on the PC

One line at the top of `.ssh/config`, one folder beside it, and the settings of Git. The rest of these files stays as it is, and turning a switch off takes everything back. What can't be taken back at once, because another program holds a file or a Linux doesn't answer, is remembered, said and tried again, at the latest at the next start. The agent refuses a Linux from the moment on in which it is turned off.

| Danger | Guard |
| --- | --- |
| The name of a server carries a command | Names, logins and addresses have a fixed set of characters, checked when they are typed, taken in and written |
| A pasted `ssh` line or a found configuration starts a program | Only address, login, port, key and the server in between count. Everything else is named and left out |
| Settings for all servers reach into ours | Each entry sets what matters itself: no forwarding, no shared connection, strict check of the server key |
| Two accounts at one Git site | A folder can have its own name, address and key. Git gets an `ssh` there that knows only this key |
| Somebody changes a setting of Git that the program has written | For each setting the program keeps what was there before and what it wrote itself. Every other value belongs to the person and stays |
| A switch writes something that nobody expected | Before it writes, it shows the lines, made by the same code that writes them |
| A folder goes from HTTPS to SSH or back | Only its address changes, only at sites whose both addresses are known, and only when nothing else decides it. A password inside an address is never shown, and never carried on |
| The app lies on a stick, and another stick has the same letter | The starter knows the drive by its number, and starts only the program that it was told. It is there only while the app starts with Windows |
| The power goes while a file is written | The new file lies on the drive before it takes the place of the old one. That holds for the person's own `.ssh/config` too |
| The vault is locked while `ssh` gets its servers | A locked vault never counts as an empty one. The servers of that moment stay in `ssh` |
| Another program holds the settings of this PC at the start | Nothing is written over them. The program looks again every few seconds, and until then it offers no new vault. What is not known yet never counts as empty, so `ssh` keeps its servers |
| Git writes a path with letters like "ö" | It is read as Git writes it. Otherwise the program would take its own settings for those of the person |
| A name of the vault means another server to the person | One name can be taken out of Windows or of one Linux. The entry keeps its lines there under a name of our own, so its address and the servers behind it go on working. Whether a name is there says `ssh -G`, never our own file |
| Git signs with the usual key in that folder | The folder always names its own signing key |
| A key goes only into the vault | The file is deleted only after a backup was read from its drive and gives the same bytes, and the file was compared once more. Deleting on an SSD isn't wiping |

**Settings** shows every one of these places under **What these switches change**.

## GitHub

A person can let the app put a key into their account at GitHub. GitHub knows an app by a number, and SSH Manager has none yet. Until then nothing of this is shown, and the app talks to nobody by itself.

| Danger | Guard |
| --- | --- |
| The app learns the password of the account | The person signs in on the page of GitHub and types a code there. The app never opens another address, also when an answer names one |
| The permission reaches too far | It is asked only for what was ticked: to add keys for a login, or keys for signatures. Neither opens code |
| The permission stays | It lies only in memory and goes when the key is there, the panel closes or the vault locks |

## A Linux on this PC

Each login of a Linux has one of three ways:

| Way | What it means |
| --- | --- |
| **SSH Manager opens the keys while the vault is open.** Recommended | No key lies in the Linux. `systemd` opens a socket for this user alone and starts `ssh-link.exe` behind it |
| **Key files there, `ssh` asks each time** | The keys lie there as files. It works without SSH Manager |
| **Key files there, `ssh` asks once, until this Linux stops** | The same, and an agent of OpenSSH that `systemd` keeps for this user alone holds the key after the first time. Every program of that login can use it until then |

In each way `ssh` knows the servers by the names that they have in the vault. A server whose key does not lie there as a file is written without one, so `ssh` says plainly that it has none.

A Linux without `systemd` can't have the first and the third way. There `ssh.exe` works, which is the `ssh` of Windows. The first look may be what starts a Linux, so it waits up to 30 seconds for the session of the user and never takes a Linux that is starting for one without `systemd`.

Scripts for a Linux go to its shell as input, never as part of a command. One that makes, copies or repairs a key writes a new file beside the old one, which only this login can read from its first byte on, and puts it in place at the end.

## Servers

- At the first visit the person confirms the server key. Later the login stops when another one answers, before a name, a key or a password goes out.
- A new server sees at most five public keys, and only such that open other servers, or the only key of the vault. With several unused keys the person chooses. A key for Git or for signatures is never shown by itself, because a public key tells who somebody is.
- A key is opened only after the server said that it would take it. A password goes out once, because two failures can lock an account.
- The public key travels as a file and never as a part of a command.
- On a Windows server one file holds the keys of all administrators. The program finds this out and asks before it writes there.
