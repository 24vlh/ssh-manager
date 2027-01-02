# Get onto a server

Choose **Add**, then **A server**. Or type a name, an address or a whole line such as `ssh mira@203.0.113.20` into the field on the first page and press `Enter`. SSH Manager finds the key that fits and opens a terminal.

## The first time

- **Is this your server?** Every server has a key of its own. Many providers show it on their page, and you can paste it to compare. Without it, go on only if the address is right and you trust your network. This matters only once. After that we stop when another key answers.
- **Which key opens it?** We ask this when you have several keys and the server may know one of them. It sees only the public half of the one that you choose.
- **The server doesn't know your key yet.** Type the password of the server once. Your public key goes there, and from then on the key opens it.
- **You have no password.** Send the line with your public key to whoever looks after the server.

## Another server key

Somebody installed the server again, or somebody else answers in its place. Ask before you trust the new key. Nothing was sent to it, no key and no password.

## A tunnel

A tunnel is a way through a server that stays open for other programs. Choose **Add**, then **A tunnel**.

- **Reach something behind the server**, for example a database. Your program opens `localhost` with the port that you choose, and the server passes it on.
- **Show something of mine on the server**, for example a site that you are making. Programs on the server open it there.
- **Browse through the server.** Enter the address as a SOCKS proxy in your browser. Every page then sees you as if you were at the server.

It runs in one of your Linuxes and keeps that one running. It goes on when you close SSH Manager, and it tries again when the connection breaks. WSL Manager shows the same tunnels. The key has to be ready in that Linux, because a tunnel can't ask you for a passphrase.

## In a terminal

Every server in your list has a name. `ssh home-server` is enough, in PowerShell, in a Windows terminal and in a Linux that you turned on in **Settings**.

To see where `ssh` knows one server, open its menu with the three dots and choose **Its name in terminals…**. There you take this one name out of Windows or of a Linux, or write it again when another program has changed the settings of ssh. The other names stay as they are.

Git Bash brings an ssh of its own, which can't ask SSH Manager. Git itself works there. Type `ssh` in PowerShell instead.
