# Objavljivanje novih verzija Note Manager-a

Ovo uputstvo opisuje kako se objavljuje nova verzija koju korisnici dobijaju kroz automatsko ažuriranje.
Korisnicima ne treba GitHub nalog: aplikacija preuzima ažuriranja direktno sa javne stranice
**Releases** repozitorijuma `Saki8707/NoteManager`. U aplikaciju nije ugrađen nijedan GitHub token.

---

## 1. Kako sistem radi (ukratko)

```
Ti: izmeniš kod → GitHub Desktop: Commit + Push → napraviš tag v1.2.3 i pošalješ ga
        │
        ▼
GitHub Actions (release.yml, ugrađeni GITHUB_TOKEN sa dozvolom contents: write)
  1. testovi  2. build  3. Velopack paket + Setup.exe  4. digitalni potpis paketa
  5. Release kao nacrt  6. dodaje potpis  7. objavljuje Release
        │
        ▼
Aplikacija kod korisnika (na pokretanju + na svakih 6 h, ili dugme „Proveri ažuriranja“)
  → vidi novu verziju i novosti → korisnik klikne „Ažuriraj sada“ → preuzimanje →
  provera SHA256 i ECDSA potpisa → rezervna kopija podataka → instalacija → ponovno pokretanje
```

- **Velopack** (biblioteka + alat `vpk`) pravi instalaciju i ažuriranja. Program se instalira u
  `%LOCALAPPDATA%\NoteManagerApp`, a podaci ostaju odvojeno u `%LOCALAPPDATA%\NoteManager`, tako da ažuriranje nikad ne dira tabove, istoriju, statistiku ni podešavanja.
- **Potpis:** GitHub Actions potpisuje svaki paket privatnim ključem iz tajne `UPDATE_SIGNING_KEY`.
  Aplikacija ima ugrađen javni ključ (`src/NoteManager.Core/Updates/UpdateSigningKey.cs`) i odbija svaki paket bez ispravnog potpisa — čak i ako bi neko podmetnuo fajl na GitHub.

---

## 2. Jednokratna priprema (radi se samo jednom)

### 2.1 Tajna za potpisivanje
Privatni ključ je napravljen na tvom računaru:

```
%USERPROFILE%\.notemanager-signing\update-signing-key.pem
```

Tajna se čuva u GitHub **okruženju `release`** (posao `package` u Release workflow-u ima `environment: release`),
tako da je dostupna tek kada ti odobriš pokretanje. Posao `publish`, koji jedini sme da piše u repozitorijum,
nema pristup ključu.

> **Dostupnost (GitHub Free):** okruženja, tajne okruženja, *Required reviewers* i pravila za grane/tagove
> rade **samo u javnim repozitorijumima**. Na Pro/Team planu tajne okruženja rade i u privatnim, ali
> *Required reviewers* i dalje samo u javnim. Zato se okruženje podešava **posle** prebacivanja na Public.
> Plan proveriš na github.com → profil → **Settings → Billing and plans**.

**Redosled (ne briši stari secret dok novi ne proradi):**

1. Otvori `https://github.com/Saki8707/NoteManager` → **Settings** → **Environments** → **New environment** → ime `release` → **Configure environment**.
2. **Required reviewers** → čekiraj → dodaj `Saki8707` → **Save protection rules**.
   (Na besplatnom planu ova opcija postoji samo za javne repozitorijume — podesi je odmah posle prebacivanja na Public.)
3. **Deployment branches and tags** → **Selected branches and tags** → **Add deployment branch or tag rule**: tag `v*`, pa još jedno pravilo: grana `main` (za probno pokretanje).
4. **Environment secrets** → **Add environment secret** → **Name:** `UPDATE_SIGNING_KEY` → **Value:** kopiraj ključ u clipboard bez prikazivanja:
   ```powershell
   Get-Content "$env:USERPROFILE\.notemanager-signing\update-signing-key.pem" -Raw | Set-Clipboard
   ```
   pa **Ctrl+V** → **Add secret** → obriši clipboard (`Set-Clipboard -Value " "`, i **Win+V → Clear all**).
5. **Provera:** pokreni probni Release (odeljak 2.4). Mora da čeka odobrenje, a posle odobrenja da prođe zeleno.
   Ako ne prođe, ništa ne briši — stari secret i dalje radi.
6. Tek posle uspešne probe: **Settings → Secrets and variables → Actions** → obriši `UPDATE_SIGNING_KEY` iz
   **Repository secrets**, pa ponovi probu (sada sigurno koristi tajnu iz okruženja).
7. Napravi **rezervnu kopiju** fajla `update-signing-key.pem` na bezbedno mesto (npr. USB ili menadžer lozinki).
   - Ključ **nikada** ne stavljaj u repozitorijum, OneDrive deljene foldere ili poruke.
   - Ako se ključ izgubi, postojeće instalacije više ne mogu da prime ažuriranje automatski — korisnici bi morali ručno da instaliraju novi Setup.exe (vidi odeljak 6).

### 2.2 Dozvole za GitHub Actions
**Settings** → **Actions** → **General** → **Workflow permissions**: ostavi podrazumevano **Read repository contents** — workflow za objavljivanje sam traži `contents: write` samo za sebe (minimalna dozvola).

### 2.3 Prva instalacija kod korisnika
Posle prve objave (verzija 1.1.0) svi korisnici jednom instaliraju:

```
https://github.com/Saki8707/NoteManager/releases/latest/download/NoteManagerApp-win-Setup.exe
```

Ovaj link uvek vodi na najnoviju verziju.

**Prelazak sa stare instalacije (Install.cmd):**
1. Pre pokretanja Setup.exe **zatvori staru verziju** (ikonica pored sata → **Izlaz**). Ako je stara verzija
   pokrenuta, nova se ne otvara (dozvoljena je samo jedna instanca) i stara instalacija ostaje do sledećeg pokretanja.
2. Pokreni `NoteManagerApp-win-Setup.exe`. Nova verzija se instalira u `%LOCALAPPDATA%\NoteManagerApp`.
3. Pri prvom pokretanju nova verzija sama uklanja: stari program (`%LOCALAPPDATA%\Programs\NoteManager`),
   njegov unos u *Settings → Apps* i prečice koje pokazuju na stari program. Prečice nove verzije ostaju.
4. Podaci (`%LOCALAPPDATA%\NoteManager`: tabovi, istorija, statistika, šabloni, podešavanja, ključ) se **ne diraju**
   i nova verzija ih odmah koristi. Ako je bilo uključeno automatsko pokretanje sa Windowsom, putanja se osvežava.
Windows može prikazati „Windows protected your PC“ (SmartScreen) jer Setup.exe nije potpisan komercijalnim sertifikatom: **More info → Run anyway**.

### 2.4 Probno pokretanje (bez objave)
Pre prve objave (i kad god menjaš workflow) proveri ceo postupak bez objavljivanja:

1. **Actions** → levo **Release** → desno **Run workflow** → grana `main`, verzija npr. `1.1.0` → **Run workflow**.
2. Workflow uradi testove, build, Velopack pakovanje, potpis i proveru potpisa, ali **ne pravi Release i ne dira tagove**.
3. Na kraju, na stranici pokretanja pod **Artifacts** stoji `NoteManager-1.1.0-proba` (Setup.exe, paketi, potpis), dostupan 7 dana — za probnu instalaciju na jednom računaru.

Fajl `docs/release-notes/<verzija>.md` mora postojati i za probu.

---

## 3. Objavljivanje nove verzije (svaki put)

Primer za verziju **1.2.0**.

1. **Izmeni kod** i proveri lokalno:
   ```powershell
   .\build.ps1
   ```
2. **Upiši broj verzije** u `src/NoteManager.App/NoteManager.App.csproj`:
   ```xml
   <Version>1.2.0</Version>
   ```
   Verzija mora biti veća od prethodne (1.1.0 → 1.1.1 za ispravke, 1.2.0 za nove funkcije, 2.0.0 za velike promene).
3. **Napiši novosti** u novom fajlu `docs/release-notes/1.2.0.md` (Markdown). Ovaj tekst korisnici vide u aplikaciji pre ažuriranja. Primer:
   ```markdown
   ## Novo u verziji 1.2.0
   - Dodat filter po datumu u istoriji.
   - Ispravljeno kopiranje praznog INC broja.
   ```
4. **GitHub Desktop:** Commit (`Verzija 1.2.0`) → **Push origin**.
5. **Napravi tag** (pokreće objavljivanje):
   - GitHub Desktop: **History** → desni klik na poslednji commit → **Create Tag…** → `v1.2.0` → **Create** → **Push origin** (tag se šalje zajedno).
   - ili na webu: **Releases** → **Draft a new release** se NE koristi — samo tag; workflow sam pravi Release.
6. **Odobri i prati build:** `https://github.com/Saki8707/NoteManager/actions` → workflow **Release** čeka odobrenje
   („Waiting for review: release“) → **Review deployments** → čekiraj `release` → **Approve and deploy** (traje ~10–15 min).
   Isto važi i za probno pokretanje.
   Zeleno = verzija je objavljena na `https://github.com/Saki8707/NoteManager/releases`.
7. Korisnici dobijaju obaveštenje „Dostupna je nova verzija“ najkasnije za 6 sati ili pri sledećem pokretanju; mogu odmah kliknuti **Podešavanja → Ažuriranja → Proveri ažuriranja**.

Pravila za tag: tačno `v` + tri broja (`v1.2.0`). Tag `v1.2` ili `1.2.0` neće pokrenuti objavljivanje.

---

## 4. Šta se objavljuje u Release-u

| Fajl | Namena |
|---|---|
| `NoteManagerApp-win-Setup.exe` | instalacija za nove korisnike (bez admin prava) |
| `NoteManagerApp-<verzija>-full.nupkg` | pun paket za ažuriranje |
| `NoteManagerApp-<verzija>-delta.nupkg` | manji paket sa razlikama u odnosu na prethodnu verziju |
| `NoteManagerApp-<verzija>-signature.json` | digitalni potpis paketa (ECDSA P-256) |
| `releases.win.json`, `assets.win.json`, `RELEASES` | spisak verzija za Velopack |
| `NoteManagerApp-win-Portable.zip` | verzija bez instalacije (ne ažurira se automatski) |

Ne briši i ne menjaj ove fajlove ručno.

---

## 5. Kada nešto ne uspe

| Problem | Rešenje |
|---|---|
| Workflow pada na „Nedostaje fajl sa novostima“ | Dodaj `docs/release-notes/<verzija>.md`, commit, obriši tag (GitHub Desktop: desni klik na tag → Delete) i napravi ga ponovo. |
| „Nedostaje GitHub tajna UPDATE_SIGNING_KEY“ | Uradi odeljak 2.1. |
| „UPDATE_SIGNING_KEY ne odgovara javnom ključu“ | U tajnu je nalepljen pogrešan ključ — nalepi ponovo sadržaj `update-signing-key.pem`. |
| Testovi padaju | Ispravi kod; Release se ne objavljuje dok testovi ne prođu. |
| Release ostao kao **Draft** | Neki korak posle pakovanja nije uspeo; pogledaj log, obriši nacrt i tag, pa ponovi. Korisnici nacrte ne vide. |
| Korisnik prijavi „Ažuriranje je odbijeno: … potpis …“ | Paket nije potpisan ispravnim ključem — ne instalira se ništa. Proveri tajnu i objavi novu verziju (npr. 1.2.1). |
| Nova verzija ima grešku | Objavi ispravku kao **višu** verziju (npr. 1.2.1). Automatsko vraćanje na nižu verziju je namerno isključeno. Hitno: korisnik može da instalira stariji Setup.exe sa stranice Releases (podaci ostaju). |

### Rezervne kopije i povratak podataka
Pre svakog ažuriranja aplikacija pravi kopiju u
`%LOCALAPPDATA%\NoteManager\backups\pre-update-<stara>-to-<nova>-<vreme>\` (poslednje 3).
Povratak: zatvori Note Manager (tray → Izlaz), kopiraj `notemanager.db`, `settings.json` i `key.dat` iz rezervne kopije u `%LOCALAPPDATA%\NoteManager` (preko postojećih), pa pokreni aplikaciju.

Ako primena ažuriranja ne uspe (npr. nestanak struje), Velopack ostavlja i pokreće prethodnu verziju.

---

## 6. Zamena ključa za potpisivanje (samo ako je ključ izgubljen ili ugrožen)

```powershell
dotnet run --project tools/UpdateKeyTool -- generate "$env:USERPROFILE\.notemanager-signing\novi-kljuc.pem" src\NoteManager.Core\Updates\UpdateSigningKey.cs
```
Zatim: zameni tajnu `UPDATE_SIGNING_KEY` novim ključem, objavi novu verziju.
Ako je stari ključ **izgubljen**, postojeće instalacije ne prihvataju pakete potpisane novim ključem — korisnici moraju jednom ručno da pokrenu novi Setup.exe (podaci ostaju).
Ako je stari ključ **ugrožen** (neko ga je video), odmah ga zameni i obavesti korisnike.

---

## 7. Ograničenja

- **GitHub API limit:** provera ažuriranja koristi javni GitHub API (60 zahteva na sat po IP adresi). Ako mnogo računara iza iste mrežne adrese proverava u istom satu, neka provera može privremeno da ne uspe — aplikacija tiho pokušava ponovo kasnije.
- **SmartScreen:** Setup.exe nije potpisan Authenticode sertifikatom (plaća se). Workflow ima mesto za to (`vpk pack --signParams`), ako firma kasnije obezbedi sertifikat.
- Automatsko ažuriranje radi samo za instalaciju preko `NoteManagerApp-win-Setup.exe` (ne za Portable.zip ni staru Install.cmd instalaciju).
