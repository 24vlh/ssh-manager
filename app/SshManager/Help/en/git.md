# Git

Once a site such as GitHub knows one of your keys, pull and push work without a password.

## Let a site know your key

1. Choose **Add**, then **GitHub or another Git site**.
2. Copy the key and paste it on the page that opens.
3. Come back. SSH Manager looks by itself whether the site knows it.

## Use a key with Git

Open the menu of a key and choose **Push and pull with it…** or **Sign my commits with it…**. One page shows which sites know the key, whether it signs, and where it counts: Git in Windows and each Linux. **Save and try it** asks the sites and lets every Git make a trial commit.

## Two accounts

Open the site in the list and add a folder. In this folder Git uses the other name, address and key. It never falls back to the usual account there.

## SSH or HTTPS

Open the site in the list. **How your folders connect** shows the repositories on this PC that SSH Manager knows, because Git asked for a key there or because you added them with **Another folder…**. Your drives are not searched. A folder that connects with HTTPS doesn't use your keys.

Open a folder to change its way. You see the address now and the new one, and only this address changes. You can change it back at any time. In a folder with an account of its own Git always uses SSH.

## Signed commits

**Settings** has **Sign my commits**. GitHub shows such a commit as verified, once it also knows the key as a signing key. **See whether Git signs** makes a trial commit in a small repository that goes away again.
