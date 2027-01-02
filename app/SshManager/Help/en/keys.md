# Keys

The list says what each key opens and what protects it.

## What protects a key

- **The vault.** Nobody reads the key while the vault is locked.
- **A passphrase.** It protects the file of the key when it lies outside the vault. The vault can keep the passphrase for you. The menu of the key shows it.
- **Unprotected file here.** The key also lies on this PC as a file without a passphrase, so every program can read it. Keep it only in the vault.
- **The agent of Windows.** Keys that you gave to it before stay there. Every program can use them, also while your vault is locked. The page **On this PC** says when it has a key of your vault, and takes it out for you.

## When a key asks

A key works by itself at its own servers. For another server, another login name or a program that SSH Manager doesn't know, it asks you first. **Deny** is always the safe answer.

**Allow until I lock** counts only for the key, the server and the program that the question names, and it ends when the vault locks. For signatures it counts for the key and for Windows or the Linux where Git runs.

## Lock one key

**Lock this key** in the menu of a key takes it away from every program at once, while the others go on. It stays locked, also after you close and open the vault, until you unlock it with the password of the vault. A file of this key outside the vault, or a copy that another agent holds, goes on working.

## Get a key out

When you take in a second file of a key that is in the vault already, for example the one for PuTTY, both are kept. The details of the key then show **Its original files**, each with the folder it came from, and give each one back exactly as it was.

The menu of a key has **Get it as a file…**. You get the original file, or one for PuTTY. It asks for the password of the vault: while the vault is open keys work, but none leaves it without the password.
