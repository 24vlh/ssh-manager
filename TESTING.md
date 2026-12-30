# Test SSH Manager

No test uses a real key, server or account. Each one makes its own, and what runs on your computer can't reach yours. Everything that changes the settings of a real Windows runs in a virtual machine or on a computer of GitHub that is thrown away. Results and passing files go to `.work`, or to the folder that `WORK` names.

## On any Linux computer

| What | Command | What it shows |
| --- | --- | --- |
| **The engine** | `bash test.sh engine`, or with names of classes | The vault and every way to cut off a save, key files of OpenSSH, PEM and PuTTY, the rules of the agent, backups, and every line for `ssh`, Git and a Linux |
| **The jobs of the window** | `bash test.sh desk`, or with names of classes | Whole jobs without a window, with the real `ssh`, `sshd` and Git. Each server is started by its test and ends with it |
| **The window** | `bash app/wine.sh`, or with a part of a check's name | The window with an invented PC, pressed and typed through as a person does |
| **Every width** | `bash app/wine.sh widths` | No screen cuts off a word or a button at any width, in both languages |
| **The words** | `python3 app/words.py` | Every sentence and every help subject is there in both languages, with the same gaps, steps and links |
| **Every screen** | `bash app/wine.sh pictures FOLDER`, or `review FOLDER` for each look and language | A picture of each screen, to look at |
| **A sign of life** | `bash app/build.sh`, then `bash app/wine.sh life` | The delivered folder starts, stays when its window closes, hands a second start over, ends at sign-out, and writes only into `Data` |

`bash test.sh` runs the first two together in about two minutes. Every class runs in a box of its own, made by `bwrap` from the package `bubblewrap`: without a network, with an empty home, and with nothing of your computer except its programs. The tests need `ssh`, `sshd`, `ssh-keygen` and Git. When `puttygen` of PuTTY is there too, or `SSHM_PUTTYGEN` names it, three more tests compare our files with those that it makes.

`app/wine.sh` needs Podman. The window runs with Wine in a container without a network and without rights, and nothing appears on your desktop. The first time it builds an image of about 4 GB. Wine draws the window, moves the focus and hears the keyboard, so a flow that fails there fails in Windows too. It says nothing about how Windows reads a panel out, about which window is in front, about the fonts of Windows, about the sign beside the clock, or about a locked PC.

Seldom Wine itself runs at address 0. No check had failed then, and the cause is open. `app/wine.sh` knows this text, runs such a part once more from its beginning and says so, with everything that the first try wrote. It does this only when no check had found a fault before the fall. That, a second fall and everything else counts as a fault at once.

## On GitHub

`.github/workflows/complete.yml` runs everything of this page that needs no Windows, each part on a computer of its own, and two builds that have to be the same. It starts after a push to a branch such as `test/1.0.0`, or by hand.

`.github/workflows/windows.yml` runs on `master` and by hand. It builds the app for both processors, checks the files, and hands exactly these files to a computer with Windows for each processor. There the program starts three times and is measured, and then the engine and the window are tested. The engine meets the real pipe, the real protection of files and the `ssh` of Windows there.

## On a real Windows

`bash app/checks.sh FOLDER win-x64` builds the tests for a computer with Windows. Bring the folder there and run `.github/check.ps1 -Checks FOLDER -Sshm PROGRAM/App/sshm.exe`. It takes the pointer and the keyboard, so use a virtual machine that you can throw away.

The complete test before a release adds what no other place can show: real servers and Git, two real Linux systems in WSL, a power cut while the vault is saved, a stick that goes away, a locked PC, and the sign beside the clock. What a person does there is in `app/SshManager.Tests/RealJobs.cs`, and it refuses to start on anything but a virtual machine. The scripts that prepare that computer are not in this repository yet.

## What no test shows yet

- The list above, until that test has run.
- Why Wine sometimes runs at address 0.
- A person who works with a screen reader.
- A window that moves between two real monitors.
