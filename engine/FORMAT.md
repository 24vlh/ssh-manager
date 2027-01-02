# The vault file, versions 1 and 2

A `.sshvault` file is one encrypted file with everything in it. This page is enough to write a program that opens it.

All numbers are unsigned, little endian and 4 bytes long unless something else is said. `HKDF(key, salt, info)` is HKDF-SHA256 with the info in ASCII and a 32-byte result. Every encryption is AES-256-GCM with a 12-byte nonce and a 16-byte tag, and the tag follows the encrypted bytes.

## Start

| Bytes | Content |
| --- | --- |
| 8 | `SSHVAULT` |
| 4 | Version, 1 or 2. A program must refuse a higher one |
| 4 | Length of the head |

## Head

| Bytes | Content |
| --- | --- |
| 16 | ID of the vault, random |
| 32 | Salt of this save, random and new each time |
| 32 | Check value: `HKDF(vault key, ID, "SSHVAULT1 check")` |
| 1 | Number of doors |
| | For each door: kind (1 byte), length, content |

A door holds the vault key, 32 random bytes, encrypted under something the person has. A kind occurs once. A door of an unknown kind is kept.

**Kind 1, password:** memory in KiB, rounds, lanes, salt (32 bytes), nonce, encrypted vault key with its tag (48 bytes). The key of the door is Argon2id version 1.3 with these values, over the password in Unicode form NFC as UTF-8. The result has 32 bytes, without a secret or additional data. Allowed are 65,536 to 1,048,576 KiB, 3 to 40 rounds and 1 to 8 lanes.

**Kind 2, recovery code:** number of the code, time it was made (8 bytes, seconds since 1970, signed), salt (32 bytes), nonce, encrypted vault key with its tag (48 bytes). The key of the door is `HKDF(code, salt, "SSHVAULT1 recovery")`.

The additional data of both is the text `SSHVAULT1 door`, the ID, the kind as one byte and the content of the door up to the end of the nonce.

After a door opened, the check value must fit.

## Body

Everything after the head is the body, encrypted with `HKDF(vault key, salt of this save, "SSHVAULT1 body")` and a nonce of zeros. The key is new for each save. The additional data is the start and the whole head.

| Bytes | Content |
| --- | --- |
| 4 | Length of the list |
| | The list, JSON in UTF-8 |
| 4 | Number of blobs |
| | For each blob: ID (16 bytes), length of what follows, encrypted bytes with their tag |

A blob is a file, byte for byte, a passphrase in UTF-8 as it was typed, or the key for the list of uses. It is encrypted with `HKDF(vault key, blob ID, "SSHVAULT1 blob")`, where the salt is the 16 bytes of the ID, a nonce of zeros and no additional data. The list names it by its ID as 32 small hexadecimal digits.

**Version 2** has the same form. A vault gets it while a key in it has `others` or is locked, or a server has `ask`. A program that knows only version 1 would throw away the files that `others` names, use the locked key, or use a key without the question that somebody wants. Every other vault has version 1.

A program must refuse bytes left over in the head or body, a kind of door that occurs twice, a door with a wrong length, a blob that is named and missing, and an entry without a version.

## List

```json
{
  "saves": [{ "number": 3, "id": "…" }],
  "savedAt": "2026-12-24T21:00:00+00:00",
  "passwordSince": "2026-12-01T09:00:00+00:00",
  "codes": 2,
  "usesKey": "…",
  "entries": [{
    "id": "…",
    "versions": [{
      "id": "…", "replaces": ["…"], "at": "2026-12-24T21:00:00+00:00", "pc": "STUDIO-PC",
      "key": {
        "name": "Home server", "public": "AAAAC3…", "comment": "",
        "privateFile": { "name": "id_ed25519_home", "blob": "…", "size": 411 },
        "publicFile": { "name": "id_ed25519_home.pub", "blob": "…", "size": 96 },
        "passphrase": "…", "ask": "EveryTime", "added": "…", "note": ""
      }
    }]
  }]
}
```

- IDs are random, 24 small hexadecimal digits. Times are ISO 8601 with their offset, with or without a fraction of a second.
- A version has a `key` or a `server`, never both. A server has `name`, `address`, `port`, `login`, `key` (ID of an entry), `through` (ID of the server that the connection goes through), `hostKeys` with `public` and `since`, `mayForward`, `git`, `isForAddress`, `added`, `note`. `git` is there when Git logs in at this address and nobody opens a terminal. It can have the `name` and the `address` that stand in a commit, and `account`, the name of the account on the site. `isForAddress` marks the one of several entries with the same address that counts when somebody uses only the address. A version with neither says that the entry was removed. Its `was` then has the `name` of the entry and `isKey`. The entry is gone when all its versions say so.
- `public` is the public key as SSH writes it, in Base64, or empty while nobody knows it. `passphrase` is the ID of a blob. Both files and the passphrase can be absent.
- `passwordSince` is the day on which the person chose the password. `pc` is the name of the PC that wrote a version. Both are only for show.
- `usesKey` is the ID of a blob with 32 random bytes from the day on which the vault was made. They are the key for the list of uses that each PC keeps beside the app, in the file `uses-` with the ID of the vault. This list never travels with the vault. The key stays the same after a new password, so a PC can read its list also when the password was changed on another one.
- `ask` is `ElsewhereOnly` or `EveryTime`. A server can have one too, and then it counts there in place of the one of its key.
- `isLocked` of a key says that no program may use it until somebody types the password of the vault. Missing means no.
- `others` of a key lists its other private files, each with `file` (`name`, `blob`, `size`), the ID of a blob with its own `passphrase` and the `folder` that it came from. The key itself has a `folder` too. Folders are only for show.
- A missing value is empty, false or zero. A missing port is 22. A missing `ask` of a key means `ElsewhereOnly`, and one of a server means that the key decides.
- Unknown fields are kept.

**Two copies of a vault.** Every version has a random ID. `replaces` names the versions before it, the nearest first and at most 256. A save leaves out every version that another one names. To put two copies together, take all versions of an entry from both and do the same. If several stay, each PC changed the entry without knowing of the other, and the person decides. A removal gives way to a change. The times are only for show.

`saves` lists the last 256 saves. A copy that does not know a save that this PC has seen is an older copy, or both went their own way.

## Recovery code

`codes` in the list is the number of the last one, also after it was ended. The next one gets the number after it, so no two papers have the same number.

Seven groups of five characters from `0123456789ABCDEFGHJKMNPQRSTVWXYZ`. The value of a character is its place, 0 to 31. The code is the first four characters of each group, 28 in all, in ASCII capitals. These 28 bytes are the key for HKDF.

The fifth character checks the group. With values as elements of the field GF(32) with the polynomial x⁵ + x² + 1, it is the sum (XOR) of the group's place counted from 0 and of the four values multiplied by x, x², x³ and x⁴. When reading, small letters count as capitals, then O as 0, I and L as 1. Spaces and dashes are left out.

## Files beside the vault

`name.sshvault.new` is a save that was not finished, `name.sshvault.previous` the vault before the last save, both in this format. A program that finds the vault gone or damaged can offer them, and says so. When both the vault and `.new` open, the content of both belongs together. They can have different vault keys under the same password, because a new recovery code brings a new key. Then the content of one is encrypted again with the key of the other, and only the doors of that one stay. `name.sshvault.lock` is open while a program saves.
