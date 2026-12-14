# TODO_NEXT — pașii următori (14.12.2026)

Prioritățile sunt propuneri; ordinea finală o decide utilizatorul.

## P1 — necesare pentru a continua cerința „Gristefauto + import PDF”

1. **Documentele PDF reale Gristefauto pe acest calculator** (facturi e-Factura, extrase MAIB, ordine de plată, „facturi scan”): fără ele importul PDF nu poate fi testat aici. După copiere: `CE_GRISTEFAUTO_DOCS=<folder> dotnet test … --filter PdfImportTests` și compararea cu `docs/PDF_IMPORT_TEST_REPORT.md`.
2. **OCR pe Linux** (PDF-uri scanate): decizie — Tesseract (`apt install tesseract-ocr tesseract-ocr-ron tesseract-ocr-rus`, implementare `IOcrEngine`) sau lucrul cu scanările doar pe Windows.
3. **Git în folderul de lucru**: `git init`, legarea la `origin`, `git reset origin/main` (arbore identic), apoi commit-ul modificărilor din 14.12.2026. De făcut la cererea utilizatorului.
4. **Configurarea Gristefauto** (`research/companies/gristefauto_company.json`, D-083): fișierul lipsește; firma se poate crea din importul bazei 1C (`contabilitate 2012/1C 2019/Gristefauto SRL`) — în baza de lucru doar cu acordul utilizatorului.

## P2 — continuarea funcțională (cerința din 14.12.2026)

5. **Unificarea reversibilă a duplicatelor** (după raportul D-093): elementul principal ales de contabil; trimiterile (`acc.entry`, rânduri, antete) mutate într-o tranzacție, cu jurnal de unificare (ce s-a mutat, de unde) și audit, ca operația să poată fi anulată; elementele secundare doar marcate pentru ștergere. Pe datele reale: 2 grupuri Gristefauto cu același IDNO.
6. **Alegerea partenerului / articolului propus** în „Проверка документа”: lista candidaților (`PartyMatch.Candidates`, `ItemMatch.Candidates`) cu buton de alegere, în loc de deschiderea formularului.
7. **Salarii din extras**: legarea plății cu documentul „Plata salariului” al perioadei (sumă, dată), repartizarea pe angajați doar din liste sigure (IDNP); fără plăți duble.
8. **Contul comisioanelor Gristefauto**: în 1C folosește 713.8.2 (D-085); setarea firmei trebuie completată în fișa firmei → Date fiscale (implicit 714.7).
9. **Istoricul prețurilor** de achiziție / vânzare per articol (prețul din nomenclator nu se suprascrie — deja respectat).
10. **Storno / facturi corectate**: identificarea în import ca documente distincte, nu duplicate (Q-15 pentru documentele dedicate).

## P3 — rămase din etapele anterioare

- Q-14 (capturile 1C), Q-15 (retururi) — așteaptă răspuns.
- VEN12 anexele 3D, 5D, 9D; IPC21 pe subdiviziuni; SIMM24 / UNIF25 (nepublicate pe sfs.md).
- Testarea pachetului Windows complet pe un Windows real (sub Wine nu se poate verifica SCRAM).

## Recomandări tehnice

- Deciziile noi de la D-091 (D-086 … D-090 pot exista pe calculatorul anterior — `Directory.Build.props` trimite la D-090).
- Copierea lui `research/companies/` (confidențial, ignorat de git) din `../Contabilitate_Enterprise/research/companies/` în acest folder, dacă se lucrează mai departe aici.
