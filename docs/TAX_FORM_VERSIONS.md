# TAX_FORM_VERSIONS — versiunile oficiale studiate (stare la 01.12.2026)

Sursa: lista oficială **https://sfs.md/ro/formular/persoane_juridice** (citită la 01.12.2026) și fișierele PDF publicate acolo (textul extras local cu `pdftotext`, doar pentru citire). Paginile **declaratie-electronica.fisc.md/declarations/add/…** răspund cu redirecționare (302) către **raportare.gov.md**, adică cer autentificare: structura lor **nu** a fost văzută și nu este reprodusă (D-070).

| Formular | Titlul oficial (sfs.md) | Versiunea folosită / publicată | Actul | Fișiere oficiale | Implementat |
|---|---|---|---|---|---|
| **TVA12** | Declarația privind TVA | Formular aplicabil din ianuarie 2023; modul de completare în vigoare din 01.01.2026 (publicat 12.01.2026) | Anexa nr.1 / nr.2 la Ordinul IFPS nr.1164 din 25.10.2012, în redacția în vigoare | formular PDF/DOCX; instrucțiunea 01.01.2023–31.12.2025; instrucțiunea în vigoare din 01.01.2026 | **Da** — 24 de boxe, formulele, cele 8 erori blocante ale instrucțiunii, anexele TVA FACT / TVA LIVR |
| **VEN12** | Declarația cu privire la impozitul pe venit (pentru agenții economici) | Aplicabilă începând cu perioada fiscală 2024 (publicat 17.12.2024) | Formularul-tip, anexă la Ordinul MF nr.99 din 25.10.2023; modul de completare — Anexa nr.2 la Ordinul MF nr.153 din 22.12.2017 (în redacția în vigoare) | Formular PDF/DOC; Instrucțiune PDF | **Da** — secțiunea principală (rândurile 010–200 cu formulele) și anexele 1D, 1.1D, 2D, 2.1D, 7D rând cu rând (D-079); 4D, 6D, 10D cu rânduri introduse și 8D (D-081); 3D, 5D, 9D nu (persoane fizice / întreprinzători; 5D nu se completează) |
| **IPC21** | Declarație privind reținerea impozitului pe venit, a primelor CNAM și a contribuțiilor CNAS calculate | Se utilizează începând cu perioada fiscală iunie 2025 (publicat 17.11.2025) | Anexa nr.1 la Ordinul MF nr.94 din 30.07.2020, modificat prin Ordinul MF nr.47 din 02.06.2025 | Forma IPC21 PDF/DOCX; Instrucțiune PDF | **Da, în mare parte** — Tabelul nr.1 toate codurile (SAL din salarii, celelalte manual), totalul 61 și suma de control; Tabelul nr.1.1; Tabelul nr.2 (persoanele asigurate). Lipsește anexa pe subdiviziuni (D-080) |
| IRM19 | Informație privind stabilirea drepturilor sociale și medicale aferente raporturilor de muncă | Aplicabilă din iulie 2024 (publicat 15.07.2024) | — (actul nu apare în titlu) | Formular PDF/DOCX; Instrucțiune PDF | **Da** — col.1–12, clasificatoarele din anexele nr.7, 8, 9 (D-075) |
| IALS21 | Nota de informare privind salariul și alte plăți efectuate de angajator | În vigoare din 08.10.2021 | — | Formular PDF/DOC; Instrucțiune; Clasificatorul codurilor țărilor | **Da** — col.1–16, TOTAL, suma de control, anexa persoanelor întreținute (D-076) |
| IU17 | Declarația cu privire la impozitul unic | Aplicabilă din decembrie 2024 (publicat 06.03.2025) | — | Formular PDF/DOCX; Instrucțiune | **Da** — codurile 010–030, suma de control, anexa ponderii activității în parc (D-077) |
| ISAPTI17 | Nota de informare privind plățile salariale efectuate de rezidentul parcului IT în folosul angajaților | Formular din 22.12.2022 | Anexele nr.3 și 4 la Ordinul MF nr.135 din 06.11.2017 | Formular PDF; Modul de completare PDF | **Da** — col.1–5, Total col.4, suma de control (D-078) |
| SIMM24 | — | **Nu apare** în lista oficială sfs.md (verificat 01.12.2026) | — | — | Nu (nu se inventează) |
| UNIF25 | — | **Nu apare** în lista oficială sfs.md (verificat 01.12.2026) | — | — | Nu (nu se inventează) |

## Versiuni anterioare găsite (arhivă sfs.md)

- TVA12: în redacția Ordinului SFS nr.44 din 31.01.2018; „Forma TVA12” valabilă 2020 – decembrie 2022; o versiune veche cu `Schema.txt`.
- VEN12: perioada 2023 (publicat 08.02.2024), perioada 2018 și 2020 (arhivă).
- IPC21: versiunile din noiembrie 2024, iulie 2024 (instrucțiune modificată prin Ordinul MF nr.75/2024), ianuarie 2024, februarie 2023, iulie 2022, ianuarie 2022, august 2021.
- IU17: actul este Ordinul MF nr.135 din 06.11.2017 (anexele 1 și 2), în redacția publicată pe sfs.md la 06.03.2025; cotele 7% și 30% sunt cele tipărite în formular.
- ISAPTI17: anexa nr.3 (formularul, bilingv) și anexa nr.4 (modul de completare, pct.1–13) la Ordinul MF nr.135 din 06.11.2017; fișierele PDF publicate pe sfs.md au data creării 22.12.2022. Niciunul dintre ele nu indică termenul de prezentare.
- IALS21: actul este Ordinul MF nr.95 din 30.07.2020 (anexele 1–3), modificat prin Ordinul nr.119/2021 (formularul publicat pe sfs.md) și prin Ordinul nr.103 din 17.09.2024 (scutirile angajaților IT; sursa: monitorul.fisc.md, 20.09.2024 — textul modificat al instrucțiunii nu este publicat separat pe sfs.md). Clasificatorul țărilor: 250 de coduri ISO 3166-1 alpha-3, preluate din anexa nr.3 publicată pe sfs.md.
- IRM19: versiunea anterioară publicată 08.02.2024. Actul: anexele nr.3 și 4 la Ordinul MF nr.126 din 04.10.2017 (modul de completare modificat prin Ordinele MF nr.14/2024 și nr.75/2024). Clasificatoarele (anexele nr.7, 8, 9) sunt luate din textul consolidat al Ordinului 126 publicat de SFS (`sfs.md/uploads/document/15/...`, versiunea din februarie 2021). Modificările ulterioare ale clasificatoarelor, dacă există, trebuie verificate pe legis.md.
- IALS18 (din 01.01.2020), IALS14.

## Format electronic

Pentru niciuna dintre versiunile curente de mai sus sfs.md nu publică o schemă XML/XSD sau un format de import (schemele publicate privesc alte formulare sau versiuni arhivate). Nu a fost găsit un API public al „Declarație electronică”. De aceea programul **nu** generează un XML „oficial” și **nu** transmite declarații (D-070); exportă valorile (CSV, PDF de lucru) pentru transcriere în sistemul oficial.

## Termene

Paginile și instrucțiunile citite nu indică termenele. Programul folosește termenele uzuale (TVA12 și IPC21: ziua de 25 a lunii următoare; VEN12: 25 martie a anului următor), marcate „de confirmat” (D-071) — contabilul le confirmă cu Codul fiscal în vigoare.

## De refăcut la fiecare modificare a formularelor

1. Verificați lista sfs.md (data publicării, „Se utilizează începând cu …”).
2. Comparați boxele / rândurile cu `backend/src/CE.Platform/Tax/TaxForms.cs`.
3. Actualizați versiunea în registrul formularelor și acest fișier; declarațiile deja generate își păstrează versiunea (câmpul `form_version`).
