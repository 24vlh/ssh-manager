# Fișiere cu chei

Pagina **Pe acest PC** arată cheile care sunt în fișiere: în folderul tău `.ssh`, într-un Linux sau în orice folder pe care îl alegi. Nu are nevoie de seif și nu schimbă nimic când se uită.

## Ce poți face cu un fișier

- **Verifică…** spune dacă parola cheii este corectă și dacă cele două jumătăți sunt împreună.
- **Compară-l…** spune dacă două fișiere conțin aceeași cheie, și atunci când au alte nume.
- **Repară-l…** apare când ssh refuză fișierul: pentru că îl pot citi și alții, pentru că rândurile lui sunt stricate sau pentru că îi lipsește jumătatea publică. Cheia rămâne aceeași.
- **Preia în seif…** pune o copie în seiful tău. Fișierul rămâne până îl ștergi.

## Creează o cheie ca fișier

**Creează o cheie…** scrie ambele jumătăți în locul pe care îl vezi. O cheie din seif este mai sigură, pentru că un fișier poate fi copiat. Dă-i fișierului o parolă, mai ales pe un stick USB: cele mai multe stickuri nu protejează niciun fișier, iar SSH Manager spune asta înainte să scrie unul acolo.

## Șterge un fișier

Înainte să dispară un fișier cu o cheie, SSH Manager spune dacă seiful tău are aceeași cheie și ce servere și setări Git folosesc fișierul. Dacă doar acest fișier are cheia, o poți prelua întâi în seif. După ștergere nimeni nu o mai poate aduce înapoi.
