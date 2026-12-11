# Note Manager

Lokalna Windows 11 aplikacija za unos napomena i kopiranje podataka u CRM, Kayako i Excel.
Bez naloga, servera, interneta i telemetrije. Interfejs je na srpskom (latinica), u stilu Windows 11 Notepada.

**Tehnologija:** C# · .NET 10 · WinUI 3 (Windows App SDK 2.7, self-contained) · SQLite (Microsoft.Data.Sqlite) ·
JSON za podešavanja · AES-256-GCM + Windows DPAPI za zaštitu podataka.

---

## 1. Instalacija

1. Preuzmite i pokrenite instalaciju (bez GitHub naloga, bez administratorskih prava):
   **https://github.com/Saki8707/NoteManager/releases/latest/download/NoteManagerApp-win-Setup.exe**
   - Program se instalira u `%LOCALAPPDATA%\NoteManagerApp`, sa prečicom na radnoj površini i u Start meniju.
   - SmartScreen može upozoriti jer instalacija nije komercijalno potpisana: **More info → Run anyway**.
   - Ako postoji starija instalacija (Install.cmd), uklanja se automatski; podaci ostaju.
2. Deinstalacija: *Settings → Apps → Note Manager → Uninstall*. Podaci u `%LOCALAPPDATA%\NoteManager` ostaju.

**Ažuriranja:** aplikacija sama proverava nove verzije (pri pokretanju i na svakih 6 sati) i prikazuje obaveštenje sa novostima.
**Podešavanja → Ažuriranja** prikazuje trenutnu i dostupnu verziju i ima dugmad **Proveri ažuriranja** i **Ažuriraj sada**.
Instalacija se izvršava tek posle potvrde, nakon provere digitalnog potpisa i pravljenja rezervne kopije podataka.
Objavljivanje novih verzija: [docs/OBJAVLJIVANJE.md](docs/OBJAVLJIVANJE.md).

Stara instalacija preko `installer/Install.cmd` i dalje radi, ali se ne ažurira automatski.

## 2. Korišćenje

| Radnja | Kako |
|---|---|
| Prepoznavanje | Nalepite tekst (npr. `INC000012345692 petar.petrovic 4.12.2026 13:44:57 …`) u gornje polje → **Prepoznaj** (Ctrl+Shift+R) popunjava User, INC broj i Napomenu za Kayako (tekst posle datuma/vremena, npr. `TEREN ZAVRŠEN [TEREN]: Zamenjen kabli`). Datum se nikad ne prepoznaje kao user i ne upisuje se nigde. Više INC brojeva → izbor; nejasan user → ručni unos; postojeće različite vrednosti (i napomena) se menjaju samo uz potvrdu. |
| Copy CRM / Kayako / Excel | Dugmad na dnu ili Ctrl+Shift+1/2/3. Zelena kvačica = trenutni izlaz tog formata je kopiran. |
| Clear / Undo Clear | Briše samo aktivni tab (Ctrl+Shift+X) / vraća prethodno stanje (Ctrl+Shift+Z). |
| Tabovi | **+** ili Ctrl+T, Ctrl+W, Ctrl+Tab, Ctrl+Shift+Tab, Ctrl+Shift+T (vrati zatvoreni). Desni klik na tab: novi, dupliraj, preimenuj, vrati zatvoreni, zatvori, zatvori ostale, zatvori sve. Prevlačenje menja redosled. |
| Pojedinačno kopiranje | Dugme za kopiranje pored svakog polja (User, INC, Kategorija, Status, Pozvan, Opis problema, obe napomene). Klik u polje služi samo za uređivanje. Dugmad se mogu sakriti u *Podešavanja → Opšta*. Ne menja kvačice ni brojač. |
| Šabloni | Dugme **Šabloni** pored napomena: ubacivanje na kursor ili zamena celog sadržaja (uz potvrdu). Upravljanje: ikonica dokumenta gore desno. |
| Zamene teksta | Otkucajte skraćenicu + razmak, npr. `tz ` → `TEREN ZAVRŠEN [TEREN]: `. Samo u opisu problema i napomenama. |
| Istorija / Statistika / Podešavanja | Ikonice gore desno (sat, grafikon, zupčanik). Esc vraća na unos. |
| Brojač | „Obrađeno: N“ dole levo; **Reset** na početku smene. |

### Podrazumevani formati (nepromenjeni u odnosu na specifikaciju)

- **CRM:** `{inc} {user} {kayako_note}`
- **Kayako:** `{user}` · prazan red · `{problem}` · prazan red · `{kayako_note}`
- **Excel:** jedan TSV red, 7 kolona: Kategorija · Status · Pozvan · INC · User · Napomena za Kayako · Napomena za portal

Datum i vreme se nikada ne dodaju u kopirani tekst.

## 3. Arhitektura

```
src/NoteManager.Core      (biblioteka, bez UI-ja — pokrivena testovima)
  Formatting/FormatEngine  šabloni formata, TSV/HTML za Excel, zaštita od formula
  Parsing/                 PasteParser (INC/user), IncValidator
  Text/                    WhitespaceCleaner, TextExpander (zamene)
  Shortcuts/               KeyChord, akcije, detekcija konflikata
  Config/                  AppSettings, SettingsStore (atomski JSON), ConfigTransfer (export/import), validacija
  Data/                    DataProtector (AES-GCM + DPAPI), NoteDatabase (SQLite: tabovi, zatvoreni tabovi, istorija, statistika)
  Services/EntryLogic      Clear/Undo, indikatori, automatski novi tab, CopyRecorder (istorija + brojač)
src/NoteManager.App       (WinUI 3)
  MainWindow.*.cs          tabovi, polja, kopiranje, automatsko čuvanje, prečice, prozor
  Views/                   Istorija, Šabloni, Statistika, Podešavanja
  Interop/                 Win32 clipboard, system tray + globalne prečice, autostart (HKCU\…\Run)
tests/NoteManager.Tests   xUnit (jedinični + integracioni sa pravom SQLite bazom i DPAPI)
tools/excel-paste-test.ps1  stvarno lepljenje u Microsoft Excel (COM)
installer/                Install.ps1 / Uninstall.ps1 / Install.cmd
```

Ključne odluke:
- **Indikatori** čuvaju hash poslednjeg kopiranog izlaza po formatu. Kvačica je uključena samo dok je trenutni izlaz identičan — resetuje se tačno kada se promeni stvarni izlaz (kategorija utiče samo na Excel, opis samo na Kayako, INC na CRM i Excel, user/Kayako napomena na sva tri). Radi i za prilagođene formate.
- **Istorija** ima interni identifikator unosa (ne INC). Prvi uspešan Copy pravi zapis, sledeći ga ažuriraju.
- **Brojanje:** unos se broji jednom, pri prvom uspešnom glavnom Copy-u (red u tabeli `stats` po identifikatoru unosa). Ponovno otvaranje iz istorije zadržava isti identifikator → nema dvostrukog brojanja. Ručni reset samo pomera početak perioda „od reseta“; unos uračunat pre reseta se posle reseta ne broji ponovo. Promena statusa/kategorije/Pozvan ažurira već uračunat red. Clear daje novi identifikator (novi unos).
- **Copy Excel** stavlja u clipboard i TSV tekst i HTML tabelu. Excel pri Ctrl+V koristi HTML: ćelije koje počinju sa `= + - @ "` dobijaju tekstualni format i prikazuju se tačno kako su unete. U čistom TSV tekstu takve vrednosti dobijaju vodeći razmak (apostrof je proveren i Excel ga ostavlja vidljivim, pa nije korišćen).
- **Clipboard:** Win32 API, uspeh se prijavljuje tek nakon što se tekst pročita nazad iz clipboarda. Ne čita se istorija clipboarda. Opciono (podrazumevano uključeno) se Windowsu šalje zahtev da sadržaj ne ulazi u Win+V istoriju i cloud sinhronizaciju.

## 4. Lokacija i zaštita podataka

Folder: `%LOCALAPPDATA%\NoteManager`

| Fajl | Sadržaj | Zaštita |
|---|---|---|
| `notemanager.db` (+ `-wal`, `-shm`) | otvoreni tabovi, zatvoreni tabovi, istorija, zbirna statistika | polja unosa šifrovana AES-256-GCM; INC za proveru duplikata čuva se samo kao HMAC |
| `key.dat` | 256-bitni ključ | Windows DPAPI (CurrentUser) — otvara ga samo isti Windows korisnik |
| `settings.json` | podešavanja, meniji, formati, šabloni, zamene, prečice, stanje prozora | nije šifrovan (ne sadrži unose; šabloni mogu sadržati tekst koji ste sami uneli) |
| `logs\errors.log` | tip greške i mesto u kodu | nikada sadržaj unosa |

- Nešifrovano u bazi: interni identifikatori, vremena, kategorija/status/pozvan (za filtere i statistiku).
- Svi SQL upiti su parametrizovani; upisi su u transakcijama (WAL, `synchronous=FULL`); JSON se upisuje atomski (privremeni fajl + zamena).
- **Ograničenja brisanja:** baza koristi `secure_delete` i posle brisanja sažima WAL (`wal_checkpoint(TRUNCATE)`). Ipak, na SSD-u, u Shadow Copy kopijama, OneDrive/backup kopijama fizičko uklanjanje starih blokova nije moguće garantovati ni proveriti — zato su podaci šifrovani. Brisanjem `key.dat` svi stari šifrovani podaci postaju nečitljivi.
- Windows clipboard istorija (Win+V) i sinhronizacija mogu zadržati kopirani tekst ako druge aplikacije ili sistemska podešavanja to dozvole; aplikacija ne menja sistemska podešavanja.
- Lokalno čuvanje mora biti u skladu sa pravilima firme.

## 5. Kompilacija

Potrebno: Windows 10/11 x64, .NET 10 SDK (Visual Studio nije potreban).

```powershell
.\build.ps1            # testovi + Excel test (ako je Excel instaliran) + Release + dist\NoteManager-Setup.zip
.\build.ps1 -SkipTests # samo paket
```

Napomena: XAML kompajler WinUI-ja ne radi sa veoma dugim putanjama; `build.ps1` zato automatski koristi privremeno slovo diska (`subst`).
Za ručni build: `dotnet build src/NoteManager.App -c Debug`, testovi: `dotnet test tests/NoteManager.Tests`.
Za testiranje sa odvojenim podacima postavite promenljivu okruženja `NOTEMANAGER_DATA_DIR`.

## 6. Rezultati testova (7. 12. 2026)

**Automatski (xUnit): 72/72 prošlo** — formati (tačni CRM/Kayako izlazi, prazni redovi, 7 Excel kolona, prazne C/G, višeredne napomene, Excel formule, bez datuma/vremena), prepoznavanje (razmaci/tabovi/novi redovi, datum ≠ user, više INC-ova, nejasan user, broj bez prefiksa), INC validacija i duplikati, razmaci, zamene (cela reč, isključene, bez petlji, duplikati), prečice i konflikti, izolacija tabova, Clear/Undo (+ potvrda, istek po roku), indikatori zavisni od izlaza, automatski novi tab, čuvanje/vraćanje sesije, šifrovanje (nema čitljivog teksta u .db/.wal), pogrešan ključ, istorija bez duplikata, rok 24 h, promena roka, ažuriranje produžava rok, zatvoreni tabovi podležu roku, brisanje, brojač, reset bez dvostrukog brojanja, izmena uračunatog unosa, export bez poslovnih podataka, odbijanje neispravnog importa, oštećen settings.json.

**Stvarno lepljenje u Microsoft Excel (tools/excel-paste-test.ps1): PROŠLO** — 5 redova × 7 kolona, i preko HTML-a i kao čist tekst: nijedna formula, prazne kolone na mestu, nema viška kolona, ispravna slova š/đ/č/ć/ž.

**Ručno provereno na ovom računaru (Windows 11, pokrenuta aplikacija):** prikaz glavnog prozora (tamna tema, Mica), prepoznavanje iz nalepljenog teksta, naziv taba = user, zamena `tz`, izbor statusa i obojena tačka na tabu, Copy CRM/Kayako/Excel sa obaveštenjem i kvačicama, sadržaj clipboarda za Excel, brojač ostaje 1 posle više kopiranja, Clear i Undo Clear, Istorija (1 zapis), Statistika, Podešavanja (Opšta, Copy formati, Prečice), **nasilno gašenje procesa → svi podaci vraćeni**, **druga instanca samo aktivira prvu**, Release build se pokreće.

**Nije izvršeno / nije provereno (označeno iskreno):**
- Automatski UI testovi (WinAppDriver/UIA) nisu napravljeni — UI je proveren ručno.
- Meni u system tray-u, dvoklik na tray ikonicu, ponašanje X → tray.
- Globalne prečice uživo i detekcija prečica zauzetih od drugih programa (kod koristi `RegisterHotKey`, neuspeh se prijavljuje u Podešavanjima).
- Automatsko pokretanje sa Windowsom (upis u `HKCU\…\Run`) i pokretanje minimizovano.
- Odspojen monitor, promena DPI između monitora, svetla tema, kompaktni režim, prevlačenje tabova, export/import kroz dijalog za fajlove.
- `Install.cmd` nije pokrenut na ovom računaru (da se ne bi menjao vaš sistem bez pitanja).

## 7. Poznata ograničenja

- Paket je velik (~236 MB) jer je Windows App SDK uključen (self-contained), pa nije potrebna posebna instalacija runtime-a.
- Instalater je PowerShell skripta (per-user), ne MSI/MSIX — MSIX zahteva potpisni sertifikat.
- „Rešeni“ i „Izdati tereni“ u statistici se prepoznaju po tačnim nazivima statusa `Resen` i `Izdat teren`; ako ih preimenujete, ta dva brojača ih više neće prepoznati.
- Zbirna statistika se čuva 400 dana.
- Ako se aplikacija pokrene iz foldera sa veoma dugom putanjom, Windows može odbiti pokretanje — instalirana verzija je u kratkoj putanji.
- Zamena teksta reaguje na kucanje razmaka; ako se tekst nalepi odjednom, skraćenice se ne proširuju (namerno).
