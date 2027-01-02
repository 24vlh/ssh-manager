# Chei

Lista spune ce deschide fiecare cheie și ce o protejează.

## Ce protejează o cheie

- **Seiful.** Nimeni nu citește cheia cât timp seiful este blocat.
- **O parolă a cheii.** Protejează fișierul cheii când este în afara seifului. Seiful poate păstra această parolă pentru tine. O vezi din meniul cheii.
- **Fișier neprotejat aici.** Cheia este pe acest PC și ca fișier fără parolă, așa că orice program o poate citi. Păstreaz-o doar în seif.
- **Agentul din Windows.** Cheile pe care i le-ai dat înainte rămân acolo. Orice program le poate folosi, și cât timp seiful tău este blocat. Pagina **Pe acest PC** spune când are o cheie din seiful tău și o scoate pentru tine.

## Când întreabă o cheie

O cheie merge singură la serverele ei. Pentru alt server, alt utilizator sau un program pe care SSH Manager nu îl cunoaște, te întreabă întâi. **Refuză** este mereu răspunsul sigur.

Un server poate avea o regulă a lui. În detaliile lui, **Cum se deschide cheia aici** spune dacă acolo cheia merge singură sau te întreabă de fiecare dată. Până alegi ceva acolo, serverul urmează cheia.

**Permite până blochez** contează doar pentru cheia, serverul și programul din întrebare și se termină când se blochează seiful. Pentru semnături contează pentru cheie și pentru Windows sau pentru Linux-ul în care merge Git.

## Adu un folder cu chei

**Dintr-un folder…** de pe pagina **Chei** caută într-un folder și în toate folderele din el, de exemplu în copia unui PC vechi. Arată fiecare cheie cu locul unde se află, cheile pe care seiful le are deja și fișierele care nu sunt chei. Nimic nu intră în seif înainte să spui tu, iar fișierele rămân unde sunt. Linkurile care duc în alte foldere nu sunt urmate.

## Blochează o singură cheie

**Blochează această cheie** din meniul unei chei o ia imediat de la orice program, iar celelalte merg mai departe. Rămâne blocată, și după ce închizi și deschizi seiful, până o deblochezi cu parola seifului. Un fișier al acestei chei din afara seifului sau o copie ținută de alt agent merge în continuare.

## Scoate o cheie

Când iei un al doilea fișier al unei chei care este deja în seif, de exemplu cel pentru PuTTY, se păstrează amândouă. Detaliile cheii arată atunci **Fișierele ei originale**, fiecare cu folderul din care a venit, și îl dau înapoi pe fiecare exact așa cum era.

**Copiaz-o în alt seif…** pune o cheie într-un al doilea seif, de exemplu unul pentru serviciu, cu parola ei, cu toate fișierele ei originale și, dacă vrei, cu serverele ei. Cere parolele ambelor seifuri. Cheia rămâne și în seiful deschis.

În meniul unei chei este **Obține-o ca fișier…**. Primești fișierul original sau unul pentru PuTTY. Se cere parola seifului: cât timp seiful este deschis cheile merg, dar niciuna nu iese din el fără parolă.
