# Test access

The test asks a server whether it lets you in with the keys of this place: your Windows account, or a login of a Linux. It logs in once and leaves again.

It changes nothing. It types no password, trusts no server key and writes nothing into the files of ssh.

## You don't get in

- **The server doesn't know the key.** Put the public half there. When the server is in your vault, open it in the list and press **Connect**.
- **Nobody has compared the server key yet.** Connect once from this place and compare it.
- **The key has a passphrase.** Without SSH Manager nobody types it here, so the test can't use this key.
- **The server doesn't answer.** Look at its address, and whether this PC is in the right network.

The words of ssh stand below the answer. Send them to whoever looks after the server when nothing here fits.
