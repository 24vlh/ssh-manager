# How it works

An SSH key opens a server without a password, and it can sign your commits. It has two halves. The public half goes to the server. The secret half stays with you.

SSH Manager keeps the secret halves in a vault, one encrypted file. While the vault is open, your keys work on this PC. When it is locked, the keys in it open nothing.

## The first steps

1. Create a vault and choose its password.
2. Take in the keys that lie on this PC, or make a new one.
3. Make a backup on another drive.

## Then every day

- Open the vault once. After that `ssh`, Git and Linux get the keys by themselves.
- Press `Ctrl+Shift+L` to lock it. It also locks together with Windows, and after 30 minutes without you.
- Close the window whenever you like. SSH Manager stays beside the clock, and **Quit** in its menu there ends it.
- Press the sign or the name at the top left to come back to the start from every page. A form with entries asks first.

## Without a vault

The page **On this PC** opens, checks, compares and makes key files. It needs no vault.

[Get onto a server](servers), [Git](git), [Keys](keys), [Key files](files), [Linux on this PC](linux), [When something is lost](vault)
