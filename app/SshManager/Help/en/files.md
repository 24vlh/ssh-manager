# Key files

The page **On this PC** shows the keys that lie in files: in your `.ssh` folder, in a Linux or in any folder that you choose. It needs no vault and changes nothing by looking.

## What you can do with a file

- **Check it…** says whether the passphrase is right and whether both halves belong together.
- **Compare it…** says whether two files hold the same key, also when they have other names.
- **Repair it…** is there when ssh refuses the file: because others can read it, because its lines are broken or because its public half is missing. The key stays the same.
- **Take it into the vault…** puts a copy into your vault. The file stays until you delete it.

## Make a key as a file

**Make a key…** writes both halves into the place that you see. A key in the vault is safer, because a file can be copied. Give a file a passphrase, above all on a USB stick: most sticks protect no file, and SSH Manager says so before it writes one there.

## Delete a file

Before a key file goes, SSH Manager says whether your vault has the same key and which servers and Git settings use the file. If only this file has the key, you can take it into the vault first. After that nobody can bring it back.
