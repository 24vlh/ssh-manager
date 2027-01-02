# Linux on this PC

**Settings** has a switch for each Linux. When it is on, `ssh` and Git there use the keys of your vault, and no key lies in this Linux. For nearly everybody this is the best way.

## Three ways

**Another way or login of a Linux** in the settings lets you choose for each login, for example for root:

- **SSH Manager opens them.** The keys stay in the vault and work while it is open.
- **ssh asks each time.** The keys lie in the Linux as files, and you type their passphrase at every login. It works without SSH Manager.
- **ssh asks once.** The keys lie there as files too. After the first time a key stays open for every program of this login, also while your vault is locked. You choose for how long: until this Linux stops, 15 minutes, 1 hour or 4 hours.

A key file in a Linux is a copy that the vault no longer protects. Whoever can read this Linux gets the file, and only its passphrase then stands in the way.

## Put a key there

Open the page **On this PC** and choose the Linux and its login. There you make a key, put one of the vault there, repair a file or delete it.

## Open and close a key there

The column **Open for ssh** on that page says which keys `ssh` and Git of this login can use without asking. **Open…** opens a key for the time that you choose, and **Close** ends it at once. The menu beside the login closes every key.

**Always, from every start** opens a key by itself whenever this Linux starts, also while SSH Manager is closed. For that its passphrase lies in this Linux, encrypted, and what opens it lies there too. So whoever can read the files of this login can use the key. Choose another time, and the passphrase is deleted there.

If the login has an agent of its own with keys in it, `ssh` asks that one for servers that are not in your vault.

## What the first way needs

- systemd, which most Linux systems have on by default
- `ssh` 8.9 or newer. An older one works too, and SSH Manager then asks you each time

If it can't be connected, type `ssh.exe` in place of `ssh` in this Linux. That is the ssh of Windows, and it knows your keys.
