# DOCUMENTATION — ghidul de utilizare Contabilitate Enterprise

Programul urmează modul de lucru din 1C:Предприятие 7.7: o fereastră principală cu meniu și bare de instrumente, iar înăuntru ferestre independente (jurnale, nomenclatoare, documente, rapoarte) care se pot suprapune, muta, redimensiona și maximiza. Jos, bara ferestrelor are câte un buton pentru fiecare fereastră deschisă; sub ea, bara de stare arată utilizatorul, firma, data de lucru și starea perioadei.

## 1. Pornire

1. Porniți `ContabilitateEnterprise` (Windows: `ContabilitateEnterprise.exe`) sau, din sursă, `dotnet run --project frontend/CE.Desktop`.
2. La prima pornire: conexiunea la PostgreSQL, apoi crearea administratorului. Instalarea pas cu pas: `docs/INSTALARE.md`.
3. Alegeți **firma** și **data de lucru** din bara de instrumente (dreapta sus). Toate jurnalele, documentele și rapoartele lucrează pe firma curentă.

## 2. Meniul principal

| Meniu | Ce conține |
|---|---|
| **Fișier** | Firme, conexiunea la baza de date, Tipărește (Ctrl+P), Ieșire |
| **Acțiuni** | comenzi pentru fereastra activă: Nou (Ins), Copiază (F9), Modifică (F2/Enter), Marchează pentru ștergere (Del), Actualizează (F5), Caută (Ctrl+F), Tipărește (Ctrl+P) |
| **Operațiuni** | planul de conturi, operație manuală, jurnal general, **contabilizarea documentelor necontabilizate** din luna de lucru, închiderea perioadei, perioade contabile, restabilirea secvenței de stoc, recalcularea rulajelor, import din 1C 7.7 |
| **Nomenclatoare** | firme; parteneri, mărfuri și servicii, materiale, gestiuni (depozite), conturi bancare, angajați, contracte, mijloace fixe; apoi nomenclatoarele auxiliare; planul de conturi, valute |
| **Documente** | pe module: **Achiziții**, **Vânzări**, **Bancă**, **Casă**, **Operațiuni contabile**, **Alte documente (gestiune)**, Mijloace fixe, Salarii — fiecare cu documentele lui și „Jurnalul...” |
| **Jurnale** | jurnalul general și jurnalele pe categorii (mai jos), registrul jurnal al înregistrărilor |
| **Rapoarte** | balanța, fișa și analiza contului, cartea mare, șahmatka, solduri pe analitică, creanțe și datorii, **solduri bancare**, **solduri de casă**, registrul de casă, stocuri, TVA, mijloace fixe, salarii, bilanț, profit și pierdere |
| **Service** | data de lucru, perioade, parametrii de salarizare, utilizatori, audit, import, conexiune |
| **Ferestre** | cascadă, aranjare, închiderea tuturor, lista ferestrelor |

Bara de instrumente: rândul **Standard** (acțiunile de mai sus, pentru fereastra activă) și rândul **modulelor**, în ordinea Firme · Parteneri · Mărfuri · Depozite | Achiziții · Vânzări · Bancă · Casă | Jurnal general · Operații contabile · Plan de conturi | Balanța · Fișa contului · Stocuri | Utilizatori. Fiecare pictogramă are indiciu la trecerea mouse-ului.

## 3. Documente și jurnale

| Modul | Documente | Jurnal și coloane |
|---|---|---|
| Achiziții | Factură de achiziție (recepția mărfurilor, materialelor, serviciilor) | *Jurnalul achizițiilor*: Nr. document, Data, Furnizor, Depozit, Valută, Total, Stare |
| Vânzări | Factură de vânzare (livrare de mărfuri, servicii) | *Jurnalul vânzărilor*: Nr. document, Data, Client, Depozit, Valută, Total, Stare |
| Bancă | Extras bancar (încasări, plăți, comisioane, transferuri între conturi — pe rânduri, cu contul corespondent), Ordin de plată (de tipărit) | *Jurnalul documentelor bancare*: Nr., Data, Cont bancar, Partener, Tip operațiune, Încasare, Plată, Valută, Stare |
| Casă | Dispoziție de încasare, Dispoziție de plată | *Jurnalul documentelor de casă*: Nr., Data, Casierie, Partener, Tip operațiune, Încasare, Plată, Valută, Stare |
| Operațiuni contabile | Operație manuală (notă contabilă), reevaluare valutară, închiderea conturilor, transferul rezultatului; documentele importate din 1C | *Jurnalul operațiilor contabile* |
| Alte documente | Transfer între depozite, Casarea stocurilor, Inventariere | *Jurnalul documentelor de gestiune*: Nr., Data, Documentul, Depozit, Stare |
| Mijloace fixe, Salarii | punere în funcțiune, amortizare, ieșire; calculul și plata salariului | jurnale proprii |

Un document există o singură dată și apare doar în jurnalul categoriei lui (și în jurnalul general).

**Documentele importate din 1C 7.7** se repartizează automat după tipul lor din 1C (ex. ТовароТрансНакл → Vânzări, ОбработкаБанка → Bancă, ПоступлениеТМЦ → Achiziții, ПриходныйОрдер → Casă), dar numai dacă înregistrările confirmă (casa — 241, banca — 242/243, vânzarea — 22x cu 61x, achiziția — 521/522). Ce nu se poate confirma apare în **Jurnale → Documente neclasificate**, cu motivul, pentru verificarea contabilului; documentele nu se modifică. **Service → Clasificarea documentelor pe jurnale** arată câte documente are fiecare jurnal, pe tipuri, seriile găsite, intervalul numerelor și controlul „jurnal general = suma jurnalelor”; dublu-clic pe un rând deschide jurnalul.

**Coloanele jurnalelor** încep cu № (numărul rândului), Data, Serie (literele de la începutul numărului, ex. „EAA” la „EAA000801381”) și Număr. Coloanele fără nicio valoare în perioada aleasă se ascund automat.

**Lucrul în jurnal.** Perioada + „Afișează”; rândul de filtre: tipul, starea (toate / contabilizate / necontabilizate / marcate), partenerul, depozitul, căutarea (număr, partener, comentariu). Prima coloană arată starea: foaie cu bifă verde = contabilizat, foaie simplă = necontabilizat, cruce roșie = marcat pentru ștergere. Coloanele se sortează din antet și se redimensionează; butonul „Coloane” alege coloanele vizibile; „Export” salvează tabelul ca CSV (Excel / LibreOffice). Clic dreapta deschide meniul contextual.

**Acțiuni:** Nou (Ins), Copiază (F9 — document nou, necontabilizat, în data de lucru), Deschide (Enter / dublu-clic), Marchează pentru ștergere (Del; un document contabilizat își pierde înregistrările), Contabilizează / Anulează contabilizarea, Storno (document invers în data de lucru), Tipărește jurnalul, Export.

**Formularul documentului.** Sus: tipul (cu roșu închis), numărul (automat), data, starea, firma; apoi partenerul, contractul, conturile, depozitul, valuta. La mijloc: tabelul pozițiilor (Nr, Articol, UM, Cont, Cantitatea, Prețul, Suma, TVA %, TVA, Total) cu editorul rândului selectat (Ins = rând nou, Del = șterge rândul). Jos: totalurile și suma în litere, **Comentariu**, **Responsabil** (cine a introdus documentul și când), butoanele **Salvează**, **Tipărește**, **OK** (salvează, contabilizează și închide), **Contabilizează / Anulează contabilizarea**, **Închide**. La închiderea unui document modificat programul întreabă „Salvați modificările?”.

**Reguli.** Un document contabilizat nu se modifică: se anulează contabilizarea, se corectează, se recontabilizează (efectele nu se dublează). Într-o perioadă închisă nu se poate salva, contabiliza sau anula nimic. Ieșirile din stoc se evaluează la cost mediu ponderat, iar stocul nu poate deveni negativ. Plata din casă nu poate depăși soldul casei. Debitul și creditul fiecărei înregistrări sunt egale prin construcție.

## 4. Nomenclatoare

Fiecare nomenclator are coloanele lui (de ex. gestiunile: Cod, Denumire, Persoana responsabilă, Tipul gestiunii; mărfurile: Cod, Denumire, Tipul, UM, Cota TVA, Prețul). Bara: Nou, Copiază, Modifică, Marchează | Actualizează, Caută, Tipărește, Export, Coloane. Jos: **Solduri** (gestiuni, mărfuri, materiale → situația stocurilor filtrată), **Act de verificare** (parteneri), **Închide**. Elementele nu se șterg fizic: se marchează pentru ștergere (afișate cu cruce roșie).

## 5. Tipărire și PDF

„Tipărește” deschide forma de tipar într-o fereastră a programului (foaia albă, ca documentul tabelar din 1C). Din ea: **Tipărește** (forma se deschide în browser pentru imprimantă) sau **Salvează PDF…** (PDF cu diacritice, fonturile încorporate). Forme: factura de achiziție, factura de vânzare, transferul, casarea, inventarierea, plus orice listă sau raport; dispozițiile de casă, ordinul de plată, actul de verificare și statul de plată au forme proprii.

## 6. Ce nu face încă

- Declarația TVA oficială și factura fiscală e-Factura (D-039).
- Documente dedicate pentru retururi și corecții de facturi — se folosește storno sau operația manuală (D-066, Q-15).
- Editarea direct în celulele tabelului documentului (se folosește editorul rândului de sub tabel).
- Rearanjarea barelor de instrumente de către utilizator.
