# Prelazak na 1.1.0, povratak i test ažuriranja 1.1.0 → 1.1.1

> ## ⚠️ Obavezno: skripte i provere pokretati iz OBIČNOG Windows PowerShell-a
> Programi koji su MSIX paketi (npr. **Claude desktop aplikacija** i PowerShell/terminal pokrenut iz nje) ne vide
> stvarni `%LOCALAPPDATA%` i deo registra — Windows im prikazuje **privatnu, preusmerenu kopiju**
> (`%LOCALAPPDATA%\Packages\<paket>\LocalCache\Local\…`). Provere i kopije napravljene odatle mogu sadržati
> **zastarele podatke** koji nisu tvoji stvarni podaci.
> - Otvori **Start meni → Windows PowerShell** i tek tamo pokreni skripte.
> - Od verzije 1.1.2 skripte to same proveravaju (probni fajl) i odbijaju rad u preusmerenom okruženju.
> - Note Manager pokretan iz takvog programa prikazuje upozorenje i isključuje ažuriranje.
>
> **Poznato stanje (15. 12. 2026):** kopije `%USERPROFILE%\NoteManager-backup\pre-1.1.0-20261215-120044` i
> `…\manual-20261215-130344` napravljene su iz preusmerenog okruženja i sadrže **zastarele podatke od 7. 12.**
> Programski deo (stari 1.0.0) u prvoj kopiji je ispravan. **Ne koristiti ih za vraćanje podataka**
> (`-RestoreData`). Ispravna kopija stvarnih podataka pre ažuriranja na 1.1.1 je
> `%LOCALAPPDATA%\NoteManager\backups\pre-update-1.1.0-to-1.1.1-20261215-123840` (napravila ju je aplikacija).

## A. Bezbedan prelazak sa stare instalacije (1.0.0, Install.cmd) na 1.1.0

Šta se menja: program prelazi iz `%LOCALAPPDATA%\Programs\NoteManager` u `%LOCALAPPDATA%\NoteManagerApp`.
Šta se NE menja: podaci u `%LOCALAPPDATA%\NoteManager` (tabovi, istorija, statistika, šabloni, zamene,
podešavanja, `key.dat`). Nova verzija ih čita bez konverzije; provereno na kopiji stvarnih podataka.

1. **Zatvori Note Manager:** ikonica pored sata → **Izlaz** (proveri da ga nema u Task Manager-u).
2. **Rezervna kopija** (samo kopira, ništa ne menja):
   ```powershell
   powershell -ExecutionPolicy Bypass -File tools\pre-upgrade-backup.ps1
   ```
   (iz običnog Windows PowerShell-a!) Prikazuje vreme poslednje izmene podataka — mora odgovarati danu kada si
   poslednji put radila u aplikaciji. Na kraju ispisuje folder kopije, npr. `%USERPROFILE%\NoteManager-backup\manual-20261216-090000`,
   i proverava kontrolne zbirove svih fajlova. **Zapiši tu putanju.** Kopija sadrži šifrovane podatke i ključ — čuvaj je kao poverljivu.
3. **Instalacija:** pokreni `NoteManagerApp-win-Setup.exe` (SmartScreen: **More info → Run anyway**).
4. **Provera posle prvog pokretanja:**
   - Tabovi, istorija, statistika („Obrađeno“), šabloni i podešavanja su isti kao pre.
   - **Podešavanja → Ažuriranja**: „Trenutna verzija: 1.1.0“, bez upozorenja da se kopija ne može ažurirati.
   - **Podešavanja → O aplikaciji → Proveri bazu podataka**: „Baza je ispravna“.
   - Folder `%LOCALAPPDATA%\Programs\NoteManager` više ne postoji; u *Settings → Apps* je jedan „Note Manager“.
   - Prečica na radnoj površini i u Start meniju otvara novu verziju.
   - Ako je bilo uključeno pokretanje sa Windowsom, ostaje uključeno (putanja je osvežena).

## B. Povratak na prethodnu instalaciju (ako nešto ne uspe)

Stara verzija 1.0.0 čita podatke i posle nove verzije (provereno njenom bibliotekom na kopiji podataka),
pa povratak podataka obično **nije potreban**.

1. Zatvori Note Manager (tray → **Izlaz**).
2. Prvo pregled bez izmena:
   ```powershell
   powershell -ExecutionPolicy Bypass -File tools\rollback-to-legacy.ps1 -Backup "<folder kopije>" -WhatIf
   ```
3. Povratak programa (podaci ostaju kakvi jesu):
   ```powershell
   powershell -ExecutionPolicy Bypass -File tools\rollback-to-legacy.ps1 -Backup "<folder kopije>"
   ```
   Deinstalira 1.1.0 (podaci ostaju), vraća stari program, prečice i unos u *Apps*.
4. Samo ako su i podaci oštećeni, dodaj `-RestoreData`: vraća podatke iz kopije, a trenutne prvo sačuva u
   `%LOCALAPPDATA%\NoteManager.pre-rollback-<vreme>`. Skripta odbija kopiju čiji su podaci **stariji** od
   trenutnih (zaštita od vraćanja zastarelih podataka), osim uz izričit `-AllowOlderData`.

## B2. Kako aplikacija (od 1.1.2) ažurira i šta beleži

Tok (svaki neuspeh = ništa se ne instalira, trenutna verzija radi dalje):
1. Preuzima **fajl potpisa**. „Nema veze“ se razlikuje od „nema potpisa“ (prvo = pokušaj kasnije, drugo = odbijeno).
2. Preuzima paket (delta ako postoji). Proverava SHA256 fajla, SHA256 iz potpisa i manifesta i ECDSA potpis.
3. Ako **sastavljeni/delta** paket ne prođe proveru zbog samog paketa (kontrolni zbir, nedostaje fajl),
   briše ga i **jednom preuzima pun paket**, pa ga **ponovo u potpunosti proverava**. Provera se nikad ne preskače.
4. Čuva stanje aplikacije, pa pravi **rezervnu kopiju** i **proverava je**: integritet baze, isti broj tabova,
   istorije, statistike i zatvorenih tabova kao živa baza, isto vreme poslednje izmene, svi zapisi se dešifruju,
   `settings.json` i `key.dat` bajt po bajt isti. Ako provera ne uspe → **ažuriranje se prekida**.
5. Tek tada instalira i ponovo pokreće aplikaciju.

Dnevnik: `%LOCALAPPDATA%\NoteManager\logs\update.log` — događaji, kodovi razloga (npr. `HashMismatchSignature`),
verzije, veličine, skraćeni kontrolni zbirovi (12 znakova) i koraci čišćenja stare instalacije
(`legacy-check`, `legacy-cleanup`). Bez sadržaja unosa i bez putanja sa korisničkim imenom.

Rezervna varijanta bez kopije programa: `dist\NoteManager-Setup.zip` (stari instalacioni paket) → `Install.cmd`.

## C. Plan testa automatskog ažuriranja 1.1.0 → 1.1.1

Preduslov: 1.1.0 je objavljena i instalirana na test računaru (ili tvom, posle koraka A).

**Priprema 1.1.1**
1. Mala, vidljiva izmena (npr. tekst u *O aplikaciji*) — bez promene formata podataka.
2. `<Version>1.1.1</Version>` u `src/NoteManager.App/NoteManager.App.csproj`.
3. `docs/release-notes/1.1.1.md` sa kratkim novostima.
4. Commit → Push → CI zelen → tag `v1.1.1` → odobrenje u Actions → Release objavljen.

**Testovi u aplikaciji 1.1.0**

| # | Korak | Očekivano |
|---|---|---|
| 1 | Pre testa: 2–3 taba sa sadržajem, jedan unos u istoriji, izmenjen šablon | — |
| 2 | Pokretanje aplikacije, sačekati ~15 s | Obaveštenje „Dostupna je nova verzija 1.1.1“ |
| 3 | **Šta je novo** | Prikazane novosti iz `1.1.1.md` |
| 4 | **Podešavanja → Ažuriranja** | Trenutna 1.1.0, dostupna 1.1.1, novosti |
| 5 | Isključen internet → **Proveri ažuriranja** | Poruka o vezi; aplikacija radi normalno |
| 6 | Isključen internet → **Ažuriraj sada** (posle uspešne provere) | Poruka da preuzimanje nije uspelo; ništa nije instalirano; 1.1.0 radi |
| 7 | Internet uključen → **Ažuriraj sada** → potvrda | Preuzimanje sa procentima, aplikacija se zatvara i sama ponovo otvara |
| 8 | Posle restarta | Verzija 1.1.1; svi tabovi, aktivni tab, istorija, statistika, šabloni i podešavanja isti |
| 9 | `%LOCALAPPDATA%\NoteManager\backups\` | Folder `pre-update-1.1.0-to-1.1.1-…` sa `notemanager.db`, `settings.json`, `key.dat` |
| 10 | **Proveri ažuriranja** u 1.1.1 | „Imate najnoviju verziju (1.1.1)“ |
| 11 | *Settings → Apps* | Jedan unos „Note Manager“, verzija 1.1.1 |
| 12 | Opciono: **Preskoči ovu verziju** pre testa 7 (na drugom računaru) | Obaveštenje se više ne prikazuje za tu verziju; ručna provera i dalje radi |

Ako bilo koji korak ne uspe: ne objavljuj link korisnicima, zabeleži poruku i
`%LOCALAPPDATA%\NoteManager\logs\errors.log` (sadrži samo tipove grešaka) i
`%LOCALAPPDATA%\velopack\velopack.log`, pa ispravku objavi kao 1.1.2.
