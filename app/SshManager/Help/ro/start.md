# Cum funcționează

O cheie SSH deschide un server fără parolă și îți poate semna commiturile. Are două jumătăți. Jumătatea publică merge la server. Jumătatea secretă rămâne la tine.

SSH Manager ține jumătățile secrete într-un seif, un singur fișier criptat. Cât timp seiful este deschis, cheile tale merg pe acest PC. Când este blocat, cheile din el nu deschid nimic.

## Primii pași

1. Creează un seif și alege-i parola.
2. Preia cheile care sunt pe acest PC sau creează una nouă.
3. Fă o copie de siguranță pe altă unitate.

## Apoi, în fiecare zi

- Deschide seiful o dată. După aceea `ssh`, Git și Linux primesc singure cheile.
- Apasă `Ctrl+Shift+L` ca să îl blochezi. Se blochează și împreună cu Windows, și după 30 de minute fără tine.
- Închide fereastra oricând vrei. SSH Manager rămâne lângă ceas, iar **Ieși** din meniul lui de acolo îl oprește.
- Apasă semnul sau numele din stânga sus ca să revii la început de pe orice pagină. Un formular cu date completate întreabă mai întâi.

## Fără seif

Pagina **Pe acest PC** deschide, verifică, compară și creează fișiere cu chei. Nu are nevoie de seif.

[Intră pe un server](servers), [Git](git), [Chei](keys), [Fișiere cu chei](files), [Linux pe acest PC](linux), [Când se pierde ceva](vault)
