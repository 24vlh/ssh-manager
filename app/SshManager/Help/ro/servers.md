# Intră pe un server

Alege **Adaugă**, apoi **Un server**. Sau scrie în câmpul de pe prima pagină un nume, o adresă ori un rând întreg, cum ar fi `ssh mira@203.0.113.20`, și apasă `Enter`. SSH Manager găsește cheia potrivită și deschide un terminal.

## Prima dată

- **Acesta este serverul tău?** Fiecare server are o cheie a lui. Mulți furnizori o arată pe pagina lor și o poți lipi ca să le compari. Fără ea, mergi mai departe doar dacă adresa este corectă și ai încredere în rețeaua ta. Contează o singură dată. După aceea ne oprim când răspunde altă cheie.
- **Ce cheie îl deschide?** Întrebăm asta când ai mai multe chei, iar serverul ar putea cunoaște una dintre ele. El vede doar jumătatea publică a celei pe care o alegi.
- **Serverul nu îți știe încă cheia.** Scrie o dată parola serverului. Cheia ta publică ajunge acolo și de atunci cheia îl deschide.
- **Nu ai o parolă.** Trimite rândul cu cheia ta publică celui care are grijă de server.

## Altă cheie a serverului

Cineva a reinstalat serverul sau altcineva răspunde în locul lui. Întreabă înainte să ai încredere în cheia nouă. Nu i s-a trimis nimic, nicio cheie și nicio parolă.

## Un tunel

Un tunel este un drum printr-un server care rămâne deschis pentru alte programe. Alege **Adaugă**, apoi **Un tunel**.

- **Ajungi la ceva din spatele serverului**, de exemplu o bază de date. Programul tău deschide `localhost` cu portul pe care îl alegi, iar serverul duce legătura mai departe.
- **Arăți pe server ceva de la tine**, de exemplu un site la care lucrezi. Programele de pe server îl deschid acolo.
- **Navighezi prin server.** Pune adresa ca proxy SOCKS în browser. Orice pagină te vede atunci ca și cum ai fi la server.

Merge într-unul dintre sistemele tale Linux și îl ține pornit. Merge mai departe când închizi SSH Manager și încearcă din nou când se rupe conexiunea. WSL Manager arată aceleași tuneluri. Cheia trebuie să fie pregătită în acel Linux, pentru că un tunel nu îți poate cere o parolă.

## Într-un terminal

Fiecare server din lista ta are un nume. Ajunge `ssh home-server`, în PowerShell, într-un terminal Windows și într-un Linux pe care l-ai pornit în **Setări**.

Ca să vezi unde știe `ssh` un server, deschide-i meniul cu cele trei puncte și alege **Numele lui în terminale…**. De acolo scoți doar acest nume din Windows sau dintr-un Linux, ori îl scrii din nou, dacă alt program a schimbat setările ssh. Celelalte nume rămân cum sunt.

Git Bash vine cu un ssh al lui, care nu poate întreba SSH Manager. Git merge acolo. Pentru `ssh` folosește PowerShell.
