# Intră pe un server

Alege **Adaugă**, apoi **Un server**. Sau scrie în câmpul de pe prima pagină un nume, o adresă ori un rând întreg, cum ar fi `ssh mira@203.0.113.20`, și apasă `Enter`. SSH Manager găsește cheia potrivită și deschide un terminal.

## Prima dată

- **Acesta este serverul tău?** Fiecare server are o cheie a lui. Mulți furnizori o arată pe pagina lor și o poți lipi ca să le compari. Fără ea, mergi mai departe doar dacă adresa este corectă și ai încredere în rețeaua ta. Contează o singură dată. După aceea ne oprim când răspunde altă cheie.
- **Ce cheie îl deschide?** Întrebăm asta când ai mai multe chei, iar serverul ar putea cunoaște una dintre ele. El vede doar jumătatea publică a celei pe care o alegi.
- **Serverul nu îți știe încă cheia.** Scrie o dată parola serverului. Cheia ta publică ajunge acolo și de atunci cheia îl deschide.
- **Nu ai o parolă.** Trimite rândul cu cheia ta publică celui care are grijă de server.

## Altă cheie a serverului

Cineva a reinstalat serverul sau altcineva răspunde în locul lui. Întreabă înainte să ai încredere în cheia nouă. Nu i s-a trimis nimic, nicio cheie și nicio parolă.

## Într-un terminal

Fiecare server din lista ta are un nume. Ajunge `ssh home-server`, în PowerShell, într-un terminal Windows și într-un Linux pe care l-ai pornit în **Setări**.

Git Bash vine cu un ssh al lui, care nu poate întreba SSH Manager. Git merge acolo. Pentru `ssh` folosește PowerShell.
