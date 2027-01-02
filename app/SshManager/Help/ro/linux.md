# Linux pe acest PC

În **Setări** este un comutator pentru fiecare Linux. Când este pornit, `ssh` și Git de acolo folosesc cheile din seiful tău și nicio cheie nu stă în acest Linux. Pentru aproape toată lumea acesta este cel mai bun fel.

## Trei feluri

**Alt fel sau alt utilizator dintr-un Linux** din setări te lasă să alegi pentru fiecare utilizator, de exemplu pentru root:

- **Le deschide SSH Manager.** Cheile rămân în seif și merg cât timp este deschis.
- **ssh întreabă de fiecare dată.** Cheile sunt în Linux ca fișiere și le scrii parola la fiecare conectare. Merge fără SSH Manager.
- **ssh întreabă o dată.** Și aici cheile sunt acolo ca fișiere. După prima dată o cheie rămâne deschisă pentru orice program al acestui utilizator, și cât timp seiful tău este blocat. Tu alegi cât: până se oprește acest Linux, 15 minute, 1 oră sau 4 ore.

Un fișier cu o cheie într-un Linux este o copie pe care seiful nu o mai protejează. Cine poate citi acest Linux are fișierul, iar atunci doar parola cheii îi mai stă în cale.

## Pune o cheie acolo

Deschide pagina **Pe acest PC** și alege Linux-ul și utilizatorul lui. Acolo creezi o cheie, pui una din seif, repari un fișier sau îl ștergi.

## Deschide și închide o cheie acolo

Coloana **Deschisă pentru ssh** de pe acea pagină spune ce chei pot folosi `ssh` și Git ale acestui utilizator fără să întrebe. **Deschide…** deschide o cheie pentru timpul pe care îl alegi, iar **Închide** o închide imediat. Meniul de lângă utilizator închide toate cheile.

**Mereu, de la fiecare pornire** deschide singură o cheie de câte ori pornește acest Linux, și cât timp SSH Manager este închis. Pentru asta parola ei stă în acest Linux, criptată, și tot acolo stă și ce o deschide. Așa că cine poate citi fișierele acestui utilizator poate folosi cheia. Alege alt timp, și parola se șterge de acolo.

Dacă utilizatorul are un agent al lui cu chei în el, `ssh` îl întreabă pe acela pentru serverele care nu sunt în seiful tău.

## Ce îi trebuie primului fel

- systemd, pe care cele mai multe sisteme Linux îl au pornit de la început
- `ssh` 8.9 sau mai nou. Merge și unul mai vechi, iar atunci SSH Manager te întreabă de fiecare dată

Dacă nu poate fi conectat, scrie `ssh.exe` în loc de `ssh` în acest Linux. Acela este ssh-ul din Windows și îți cunoaște cheile.
