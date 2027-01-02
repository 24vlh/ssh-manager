# Chei

Lista spune ce deschide fiecare cheie și ce o protejează.

## Ce protejează o cheie

- **Seiful.** Nimeni nu citește cheia cât timp seiful este blocat.
- **O parolă a cheii.** Protejează fișierul cheii când este în afara seifului. Seiful poate păstra această parolă pentru tine. O vezi din meniul cheii.
- **Fișier neprotejat aici.** Cheia este pe acest PC și ca fișier fără parolă, așa că orice program o poate citi. Păstreaz-o doar în seif.
- **Agentul din Windows.** Cheile pe care i le-ai dat înainte rămân acolo. Orice program le poate folosi, și cât timp seiful tău este blocat. Pagina **Pe acest PC** spune când are o cheie din seiful tău și o scoate pentru tine.

## Când întreabă o cheie

O cheie merge singură la serverele ei. Pentru alt server, alt utilizator sau un program pe care SSH Manager nu îl cunoaște, te întreabă întâi. **Refuză** este mereu răspunsul sigur.

**Permite până blochez** contează doar pentru cheia, serverul și programul din întrebare și se termină când se blochează seiful. Pentru semnături contează pentru cheie și pentru Windows sau pentru Linux-ul în care merge Git.

## Blochează o singură cheie

**Blochează această cheie** din meniul unei chei o ia imediat de la orice program, iar celelalte merg mai departe. Rămâne blocată, și după ce închizi și deschizi seiful, până o deblochezi cu parola seifului. Un fișier al acestei chei din afara seifului sau o copie ținută de alt agent merge în continuare.

## Scoate o cheie

Când iei un al doilea fișier al unei chei care este deja în seif, de exemplu cel pentru PuTTY, se păstrează amândouă. Detaliile cheii arată atunci **Fișierele ei originale**, fiecare cu dosarul din care a venit, și îl dau înapoi pe fiecare exact așa cum era.

În meniul unei chei este **Obține-o ca fișier…**. Primești fișierul original sau unul pentru PuTTY. Se cere parola seifului: cât timp seiful este deschis cheile merg, dar niciuna nu iese din el fără parolă.
