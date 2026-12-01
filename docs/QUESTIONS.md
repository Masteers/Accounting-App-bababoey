# QUESTIONS — întrebări care necesită confirmarea utilizatorului

| ID | Întrebare | Recomandarea mea |
|---|---|---|
| Q-01 | Confirmați stack-ul C#/.NET + Avalonia + PostgreSQL (D-003)? Sau preferați aplicație web? | ✅ **Răspuns 2026-11-30: confirmat** |
| Q-02 | O singură bază multi-companie (D-005) sau bază separată per firmă ca în 1C? | ✅ **Răspuns 2026-11-30: confirmat (o singură bază)** |
| Q-03 | Limba interfeței: doar română, sau română + rusă? | Română, cu resurse pregătite pentru rusă |
| Q-04 | Utilizatori simultani / rețea: aplicația va rula pe un singur PC sau pe mai multe calculatoare cu server comun? | Server PostgreSQL comun |
| Q-05 | Metoda de evaluare a stocurilor: CMP (cost mediu ponderat) sau FIFO? Per firmă configurabil? | Aplicat implicit CMP (D-033); FIFO încă neimplementat — confirmați dacă vă trebuie |
| Q-06 | Ce companii se importă primele din 1C 7.7 și de la ce dată (solduri inițiale)? | O firmă de test mică (ex. GGM / Radcom), apoi una mare |
| Q-07 | Care este „Baza Curată Copy” de referință: `baza_curata - Copy2018 - Copy` (config 2022, constantele Divas SRL) sau `baza_curata` (config 2018, „FirmaNoastra SRL”)? | Copy 2022 — cea mai nouă; structura de tabele e identică |
| Q-08 | Ce documente/rapoarte din cele 82/101 vă sunt indispensabile, în afara celor utilizate frecvent (RESEARCH §2.4)? | Prioritizare după utilizare reală |
| Q-09 | Ce integrări fiscale sunt necesare acum (e-Factura SFS, declarații XML, client-bank)? | e-Factura + extras bancar import în etapele 4–6 |
| Q-10 | Este nevoie de evidența firmelor cu regim special (GȚ, notari, II — contabilitate simplificată / partidă simplă)? Mai multe baze sunt GȚ și birouri notariale. | Da, ca profil de companie |
| Q-11 | Arhivele `.rar/.7z` din `contabilitate 2012` și `contabilitate 2012.rar` (935 MB) — trebuie analizate sau sunt copii de backup? | Considerate backup-uri; nu au fost dezarhivate |
| Q-12 | Inițializăm un depozit git separat pentru `Contabilitate_Enterprise`? (`/home/goofy` este deja un depozit git la nivel de home) | Da, depozit propriu, cu `research/companies` exclus |
| Q-13 | Pentru e-Factura și depunerea declarației TVA: aveți acces la serviciile SFS (cont, certificat/semnătură electronică) și documentația XML oficială? Preferați export de fișier pentru încărcare manuală sau transmitere automată? | Export de fișier XML pentru încărcare manuală, după primirea schemei oficiale |
| Q-14 | Instrucțiunea din 01.12.2026 descrie două capturi (o factură de achiziție „ALIŞ SƏNƏDİ № KAS-000001” în AZN și „Справочник: Склады”), dar imaginile primite sunt altele (formularul „Отгрузка товаров”, meniurile Операции / Журналы / Отчеты, nomenclatoarele „Задачи” și „Клиенты”). Trimiteți capturile descrise? | S-au folosit imaginile primite; structura „Склады” (Cod, Denumire, MOL, Tip, butoanele Solduri/Închide) s-a implementat după descriere; datele din descriere nu au fost introduse |
| Q-15 | Pentru retururi (către furnizor, de la client) și corecții de facturi doriți documente dedicate? Dacă da: ce înregistrări folosiți în practică (ex. retur la furnizor Dt 521 Ct 217 + storno TVA; retur de la client Dt 611 Ct 221, Dt 217 Ct 711)? | Până la răspuns: storno din jurnal sau operație manuală (D-066) |
