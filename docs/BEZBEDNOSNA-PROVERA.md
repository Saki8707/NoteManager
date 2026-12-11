# Bezbednosna provera pre prelaska repozitorijuma na Public (11. 12. 2026)

Provereno: svi trenutni fajlovi i **cela Git istorija** (2 commita: `39176ca Initial commit`, `6949b13 Update .gitignore`, grana `main` i `origin/main`).

## Šta je pretraženo
- INC brojevi (`INC` + cifre) i brojevi od 12 cifara
- korisnička imena oblika `ime.prezime`
- e-mail adrese, GitHub/AWS tokeni, privatni ključevi, lozinke, API ključevi
- lične putanje (`C:\Users\…`, OneDrive), IP adrese
- fajlovi baze (`*.db`), ključevi (`key.dat`, `*.pem`), podešavanja, logovi, specifikacija (`.docx`), build izlazi

## Nalazi

| # | Nalaz | Gde | Ozbiljnost | Stanje |
|---|---|---|---|---|
| 1 | INC broj i korisničko ime iz primera u specifikaciji — moguće stvarni podaci | README, polje za lepljenje, primeri u kodu, testovi — **i u Git istoriji** | Visoka | Zamenjeni izmišljenim (`INC000012345692`, `petar.petrovic`) u trenutnim fajlovima. **Istorija i dalje sadrži stare vrednosti** — vidi „Potrebna radnja“. |
| 2 | Lična e-mail adresa u metapodacima commitova (autor/committer) | Git istorija | Srednja | Postaje javna sa repozitorijumom. Vidi „Potrebna radnja“. |
| 3 | Baza, ključevi, podešavanja, logovi, `.docx`, `dist/` | — | — | Nisu u repozitorijumu ni u istoriji; `.gitignore` ih isključuje (`*.db`, `*.pem`, `*.key`, `*.log`, `dist/`, `Releases/`, …). |
| 4 | Tokeni, lozinke, privatni ključevi | — | — | Nisu pronađeni. Privatni ključ za potpis ažuriranja je van repozitorijuma (`%USERPROFILE%\.notemanager-signing`). |
| 5 | Ostali primeri (`pera.peric`, `mika.m`, `jelena`, `INC000000000001`) | testovi | Nema | Izmišljeni podaci. |
| 6 | Podrazumevani šabloni i zamene („TEREN ZAVRŠEN [TEREN]:“ …) | `AppSettings.cs` | Niska | Opšte poslovne fraze iz specifikacije; nema ličnih podataka. Proceni da li su interne fraze firme prihvatljive za javnost. |

## Urađeno (11. 12. 2026)

- Lokalna istorija je zamenjena jednim čistim commitom od očišćenog stanja; stari commitovi su uklonjeni iz lokalnog repozitorijuma.
- Autor novog commita je `Saki8707 <Saki8707@users.noreply.github.com>` (lični e-mail nije u istoriji); isti e-mail je postavljen za ovaj repozitorijum.
- Na GitHub-u i dalje postoji stara istorija dok se repozitorijum ne obriše i ponovo napravi (koraci ispod).

## Potrebna radnja pre prebacivanja na Public

Stari INC broj, korisničko ime i e-mail ostaju vidljivi u starim commitovima čak i posle izmene fajlova.
GitHub može da čuva i prepisane (force-push) commitove dostupne preko direktnog SHA linka, zato je najbezbednije:

1. U GitHub Desktop-u: **File → Options → Git** — postavi e-mail na GitHub „noreply“ adresu
   (GitHub → Settings → Emails → uključi *Keep my email addresses private* i kopiraj adresu `…@users.noreply.github.com`).
2. Napraviti **novu istoriju sa jednim čistim commitom** od trenutnog (očišćenog) stanja.
3. Na GitHub-u **obrisati repozitorijum** `Saki8707/NoteManager` i napraviti ga ponovo (isto ime), pa poslati čistu istoriju.
4. Tek tada prebaciti na **Public**.

Koraci 2–3 brišu staru istoriju i ne mogu se poništiti.

## Ponovna provera
Skripta za ponovnu proveru celog repozitorijuma i istorije ostaje dostupna u razvoju; pre svake objave preporučuje se kratka provera da u commit nisu ušli stvarni podaci iz rada (INC brojevi, korisnici, napomene).
