# Linux pe acest PC

În **Setări** este un comutator pentru fiecare Linux. Când este pornit, `ssh` și Git de acolo folosesc cheile din seiful tău și nicio cheie nu stă în acest Linux. Pentru aproape toată lumea acesta este cel mai bun fel.

## Trei feluri

**Alt fel sau alt utilizator dintr-un Linux** din setări te lasă să alegi pentru fiecare utilizator, de exemplu pentru root:

- **Le deschide SSH Manager.** Cheile rămân în seif și merg cât timp este deschis.
- **ssh întreabă de fiecare dată.** Cheile sunt în Linux ca fișiere și le scrii parola la fiecare conectare. Merge fără SSH Manager.
- **ssh întreabă o dată, până se oprește acest Linux.** Și aici cheile sunt acolo ca fișiere. După prima dată orice program al acestui utilizator le poate folosi, și cât timp seiful tău este blocat.

Un fișier cu o cheie într-un Linux este o copie pe care seiful nu o mai protejează. Cine poate citi acest Linux are fișierul, iar atunci doar parola cheii îi mai stă în cale.

## Pune o cheie acolo

Deschide pagina **Pe acest PC** și alege Linux-ul și utilizatorul lui. Acolo creezi o cheie, pui una din seif, repari un fișier sau îl ștergi.

## Ce îi trebuie primului fel

- systemd, pe care cele mai multe sisteme Linux îl au pornit de la început
- `ssh` 8.9 sau mai nou. Merge și unul mai vechi, iar atunci SSH Manager te întreabă de fiecare dată

Dacă nu poate fi conectat, scrie `ssh.exe` în loc de `ssh` în acest Linux. Acela este ssh-ul din Windows și îți cunoaște cheile.
