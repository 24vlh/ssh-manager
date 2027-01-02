# Setări

## Unde merg cheile tale

Fiecare comutator este o alegere separată. Înainte să scrie ceva, îi vezi rândurile, iar ele se scriu numai după ce spui da. Când îl oprești, tot ce s-a scris pentru el se retrage. Setările tale de ssh și Git rămân cum erau. **Ce schimbă aceste comutatoare** numește fiecare fișier.

Dacă alt program ține ocupat unul dintre aceste fișiere, alegerea ta rămâne valabilă. Prima pagină spune atunci ce lipsește, iar SSH Manager încearcă singur din nou.

## Când se blochează seiful

- **Împreună cu Windows.** Este pornit de la început. Cheile tale merg din nou după ce deschizi seiful.
- **După un timp fără mine.** La început sunt 30 de minute în care nimeni nu a atins tastatura sau mouse-ul. Alege 5 minute pe un PC la care ajung și alții. Se numără și orele în care PC-ul a dormit.

Cu **Niciodată** și fără primul comutator seiful rămâne deschis până îl blochezi, oprești SSH Manager sau te deconectezi.

## Să fie gata când mă conectez

SSH Manager așteaptă lângă ceas și cere parola când un program are nevoie de o cheie.

Dacă SSH Manager se află pe o unitate amovibilă, în rețea sau pe o unitate cu BitLocker, unitatea poate lipsi la conectare. Atunci poți alege **Păstrează-l pe acest PC**. Acest mic program pornește odată cu Windows, așteaptă lângă ceas exact această unitate și pornește SSH Manager de pe ea. Nimic de pe alt stick nu pornește. Nu păstrează chei sau parole și dispare când oprești comutatorul. Dacă unitatea nu se mai întoarce, apasă semnul cu butonul drept al mausului și alege **Nu mai aștepta la conectare**.

## Să pornească atunci când este nevoie de o cheie

Când SSH Manager este închis, iar Git sau un Linux conectat are nevoie de o cheie, pornește singur. Fereastra lui nu apare, ci doar întrebarea despre parola seifului. Fără răspuns nimeni nu primește o cheie. Pentru asta Git ajunge la ssh printr-un mic ajutor al lui SSH Manager. Un ssh pe care îl scrii într-un terminal Windows nu pornește nimic. Cu comutatorul oprit nu se pornește nimic, iar Git folosește direct ssh.
