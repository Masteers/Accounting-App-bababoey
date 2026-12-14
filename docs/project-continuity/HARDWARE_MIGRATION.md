# HARDWARE_MIGRATION — mediul de lucru actual (14.12.2026)

## Mediul constatat

| Element | Valoare |
|---|---|
| Sistem de operare | Debian GNU/Linux 13 (trixie), kernel 6.12.117+deb13-amd64, x86_64 |
| Procesor / memorie / disc | 8 fire, 31 GiB RAM, 231 GB liberi din 469 GB |
| .NET | SDK 10.0.404, runtime Microsoft.NETCore.App 10.0.15 (proiectul cere `net10.0` → compatibil) |
| Docker | instalat; containerul de dezvoltare `ce-postgres` (`postgres:17-alpine`) rulează pe `127.0.0.1:5433` |
| PostgreSQL al sistemului | 17 (serviciul `postgresql` activ pe `127.0.0.1:5432`; binarele în `/usr/lib/postgresql/17/bin`) — nefolosit de aplicație, folosit doar de testul bazei locale |
| Unelte | `psql`, `pdftotext`, `python3`, `wine` prezente; **`tesseract` absent**; `pg_ctl` nu e în PATH (există în `/usr/lib/postgresql/17/bin`) |
| Depozitul GitHub | `Masteers/Accounting-App-bababoey`, `main` = `a6cad0a` |

## Diferențe față de configurația presupusă a proiectului

| Diferență | Efect | Soluția recomandată / aplicată |
|---|---|---|
| Ultima dezvoltare (05.12.2026, D-083 … D-085) s-a făcut pe **Windows** (OCR Windows.Media.Ocr, raportul PDF „OCR local Windows”) | Pe Linux, `Directory.Build.props` rămâne la `net10.0` fără OCR: PDF-urile **scanate** nu se recunosc (cele cu text — e-Factura, extrase MAIB — da) | Recomandat (nu s-a instalat nimic): fie testarea OCR pe Windows, fie un motor OCR pentru Linux (Tesseract, `apt install tesseract-ocr tesseract-ocr-ron tesseract-ocr-rus`) implementat ca `IOcrEngine` — decizia utilizatorului |
| Folderul proiectului este o descărcare ZIP de pe GitHub (fără `.git`) | Modificările nu au istoric git în acest folder | Recomandat: `git init` + `git remote add origin …` + `git fetch` + `git reset origin/main` (arborele e identic cu `a6cad0a`, deci rămân doar modificările noi) — la cererea utilizatorului, înainte de commit |
| Istoria git de pe GitHub a fost înlocuită (commit fără părinte) | Istoricul 01.12 – 04.12.2026 (8 commit-uri) există doar în `../Contabilitate_Enterprise/.git` | Nu se modifică nimic; istoricul se citește de acolo (CHANGELOG) |
| PDF-urile reale Gristefauto și `research/companies/gristefauto_company.json` lipsesc | Testul `PdfImportTests` nu are documente (se oprește singur) | Copierea documentelor pe acest calculator și setarea `CE_GRISTEFAUTO_DOCS=<folder>` |
| `config/appsettings.Development.json` lipsește în acest folder (există în `../Contabilitate_Enterprise/config/`) | `dotnet run` din acest folder nu găsește baza de dezvoltare (AppConfig caută doar în folderele părinte) | **Nu** rulați `./scripts/dev-db.sh` fără fișier: ar genera o parolă nouă, iar volumul existent `ce-pgdata` păstrează parola veche (conexiunea ar eșua). Copiați fișierul: `cp ../Contabilitate_Enterprise/config/appsettings.Development.json config/` (ignorat de git, conține parola) sau folosiți `CE_CONNECTION`. Nu s-a făcut automat. |
| Baza de dezvoltare `ce-postgres` are migrările 0001–0019 și firma Alexcon Service SRL (1 892 documente) | Prima pornire a aplicației din acest folder va aplica 0020–0023 | Migrările 0020–0023 sunt doar adăugări (tabele / coloane noi, fără `drop`, `delete`, `update` de date) — verificat |
| Testcontainers folosește Docker | Testele pornesc containere PostgreSQL temporare | Funcționează (verificat) |

## Modificări făcute pentru noul hardware

- Niciuna la sistem: nu s-a instalat, dezinstalat sau reconfigurat nimic; nu s-au atins `.env`, configurațiile sau bazele existente.
- Codul compilează și testele rulează pe Linux fără modificări de configurare (rezultatele în `CHANGELOG.md`).
