# Contabilitate Enterprise — instalare

Programul este un singur fișier executabil, fără alte dependențe (.NET este inclus):

| Sistem | Fișier |
|---|---|
| Windows 10/11 (64 biți) | `ContabilitateEnterprise.exe` |
| Linux (64 biți) | `ContabilitateEnterprise` (`chmod +x ContabilitateEnterprise`, apoi `./ContabilitateEnterprise`) |

## 0. Windows — pachetul complet (fără alte instalări)

Arhiva **`ContabilitateEnterprise-windows-complet.zip`** conține programul și un server PostgreSQL 17 portabil (dosarul `pgsql`):

1. Dezarhivați toată arhiva într-un dosar (ex. `C:\Contabilitate`) — `ContabilitateEnterprise.exe` și dosarul `pgsql` trebuie să rămână împreună.
2. Porniți **`ContabilitateEnterprise.exe`**. La prima pornire programul creează singur baza de date locală (~30 de secunde), apoi cere crearea contului de administrator.
3. Gata — de fiecare dată programul pornește serverul local și îl oprește la închidere. Nu se instalează niciun serviciu Windows și nu sunt necesare drepturi de administrator.

- Datele: `%LOCALAPPDATA%\Contabilitate_Enterprise\pgdata` (jurnalul serverului: `pgserver.log` în același dosar). Serverul ascultă doar pe `localhost`, cu o parolă generată aleator la prima pornire, păstrată în setările conexiunii (`%APPDATA%\Contabilitate_Enterprise\appsettings.json`).
- Dacă apare mesajul despre **Microsoft Visual C++ Redistributable**, instalați-l de la Microsoft (https://aka.ms/vs/17/release/vc_redist.x64.exe) și reporniți programul.
- Copie de siguranță: cu programul închis, copiați dosarul `pgdata`; sau, cu programul pornit, `pgsql\bin\pg_dump -h localhost -p 55432 -U contabil -Fc contabilitate > copie.dump`.
- Pentru lucrul în rețea (mai mulți utilizatori pe aceeași bază) folosiți un server PostgreSQL instalat (secțiunea 1): **Fișier → Conexiune la baza de date**.
- Licența PostgreSQL: `pgsql\server_license.txt`.

## 1. Serverul de baze de date (o singură dată)

Programul păstrează datele în **PostgreSQL 14 sau mai nou** (gratuit). Serverul poate fi pe același calculator sau pe un calculator din rețea, folosit de mai mulți utilizatori simultan.

- **Windows:** instalați PostgreSQL de pe https://www.postgresql.org/download/windows/ (programul de instalare EDB). Rețineți parola utilizatorului `postgres` aleasă la instalare.
- **Linux (Debian/Ubuntu):** `sudo apt install postgresql`, apoi creați un utilizator cu parolă, de ex.:
  `sudo -u postgres psql -c "create user contabil with password 'PAROLA' createdb;"`

## 2. Prima pornire

1. Porniți programul. Se deschide fereastra **Conexiune la baza de date** (în pachetul Windows complet — doar dacă baza locală nu a putut fi creată; acolo există și butonul „Folosește baza locală inclusă”).
2. Completați: server (`localhost` sau adresa calculatorului-server), port (`5432`), numele bazei (ex. `contabilitate`), utilizatorul și parola PostgreSQL. Lăsați bifat „Creează baza de date dacă nu există”.
3. **Testează** → **Salvează**. Tabelele se creează automat.
4. Creați contul de **administrator** al programului (login + parolă — diferite de parola PostgreSQL).
5. Creați firma (Nomenclatoare → Firme → Adaugă) sau importați-o din 1C 7.7 (Service → Import din 1C 7.7).

Setările conexiunii se salvează în:
- Windows: `%APPDATA%\Contabilitate_Enterprise\appsettings.json`
- Linux: `~/.config/Contabilitate_Enterprise/appsettings.json`

Alternativ, un fișier `appsettings.json` pus lângă executabil (model: `appsettings.example.json`) sau variabila de mediu `CE_CONNECTION`.
Se pot schimba oricând din meniul **Fișier → Conexiune la baza de date**.

## 3. Importul din 1C:Предприятие 7.7

**Service → Import din 1C 7.7…** → alegeți folderul infobazei (cel cu `1Cv7.MD`, `1SACCS.DBF`, `1SENTRY.DBF`…) → **Analizează** → **Importă**.

- Fișierele 1C se deschid **doar pentru citire**; nu se modifică nimic în 1C.
- Se creează o firmă nouă cu rechizitele, planul de conturi, nomenclatoarele și toate documentele cu înregistrări contabile.
- La final se afișează reconcilierea: rulajele fiecărui cont comparate cu cele din 1C.
- Aceeași firmă (același cod fiscal) nu se importă de două ori.
- Opțional „Doar soldurile inițiale la data…”: se preiau soldurile din 1C la data aleasă și doar documentele de la acea dată încolo (reconcilierea compară atunci soldurile finale).
- Bazele vechi (configurații dinainte de 2020) se importă cu planul de conturi din 1C; legăturile cont → nomenclator deduse automat apar în avertismente și trebuie verificate.

Din linia de comandă (Linux; util pentru importuri repetate):
`./ContabilitateEnterprise --import-1c "/cale/catre/infobaza" --as admin`
sau, doar cu soldurile la o dată: `./ContabilitateEnterprise --import-1c "/cale/catre/infobaza" --as admin --opening 2021-01-01`

## 4. Probleme

- Erorile neprevăzute se scriu în `crash.log` (în același folder cu setările). Trimiteți acest fișier la suport.
- „Nu se poate conecta”: verificați că serviciul PostgreSQL rulează, portul și parola; pe un server din rețea, `listen_addresses` și `pg_hba.conf` trebuie să permită conexiunea.
- Copii de siguranță: `pg_dump -Fc contabilitate > copie.dump` (restaurare: `pg_restore -d contabilitate copie.dump`).
