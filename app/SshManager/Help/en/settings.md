# Settings

## Where your keys work

Each switch is a choice of its own. Before one writes anything, you see its lines, and they are written only after your yes. Turning one off takes back everything that was written for it. Your own settings of ssh and Git stay as they were. **What these switches change** names every file.

If another program holds one of these files, your choice still counts. The first page then says what is missing, and SSH Manager tries again by itself.

## When the vault locks

- **Together with Windows.** It is on from the start. Your keys work again after you open the vault.
- **After a time without me.** From the start these are 30 minutes in which nobody touched the keyboard or the mouse. Take 5 minutes on a PC that others can reach. The hours in which the PC slept count too.

With **Never** and without the first switch the vault stays open until you lock it, quit SSH Manager or sign out.

## Be ready when I sign in

SSH Manager waits beside the clock and asks for the password when a program needs a key.

## Start when a key is needed

When SSH Manager is closed and Git or a connected Linux needs a key, it starts by itself. Its window stays away, and only the question for the password of the vault comes. Without an answer nobody gets a key. For this Git reaches ssh through a small helper of SSH Manager. An ssh that you type in a Windows terminal starts nothing. With the switch off nothing is started, and Git uses ssh directly.
