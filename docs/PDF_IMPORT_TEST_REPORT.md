# Testul importului din PDF pe documentele reale Gristefauto SRL
Rulat: 05.12.2026 12:50; OCR: OCR local Windows (ro-RO); pentru documente scanate în rusă instalați în Windows funcția opțională „Russian OCR” (Language.OCR~~~ru-RU)

## 1. Încărcarea unui PDF bancar (extras MAIB 09.02.2026)
Stare după încărcare: Загружен; după recunoaștere: Проверен; verificare: Проверен
| Document | Câmp | În PDF | Extras | Rezultat |
|---|---|---|---|---|
| Extras 09.02.2026 | Tip | bank_statement | bank_statement | ✔ |
| Extras 09.02.2026 | Titular IDNO | 1019600055939 | 1019600055939 | ✔ |
| Extras 09.02.2026 | IBAN | MD46AG000000022513859416 | MD46AG000000022513859416 | ✔ |
| Extras 09.02.2026 | Banca (IDNO) | 1002600003778 | 1002600003778 | ✔ |
| Extras 09.02.2026 | Sold inițial | 73398.16 | 73398.16 | ✔ |
| Extras 09.02.2026 | Total intrări | 10000.00 | 10000.00 | ✔ |
| Extras 09.02.2026 | Total ieșiri | 42970.92 | 42970.92 | ✔ |
| Extras 09.02.2026 | Sold final | 40427.24 | 40427.24 | ✔ |
| Extras 09.02.2026 | Nr. tranzacții | 18 | 18 | ✔ |

## 2. Identificarea unei încasări
Încasare: 05.02.2026 10000,00 de la 'BUSINESS AUTORENT' S.R.L. (IDNO 1022600008155), categoria partner, „Plata pentru reparatii auto”

## 3. Identificarea unei plăți
Plăți „partner”: 6 în sumă de 32149,12
Plăți „commission”: 9 în sumă de 96,80
Plăți „treasury”: 2 în sumă de 10725,00
Exemplu: 02.02.2026 −3000,00 către ALEXCON SERVICE S.R.L. (IDNO 1014600037671, IBAN MD55AG000000022513561561), doc. 30

## 4. Încărcarea unei facturi de intrare (e-Factura EBO000017472)
| Document | Câmp | În PDF | Extras | Rezultat |
|---|---|---|---|---|
| EBO000017472 | Tip | purchase_invoice | purchase_invoice | ✔ |
| EBO000017472 | Seria, nr. | EBO000017472 | EBO000017472 | ✔ |
| EBO000017472 | Cumpărător IDNO | 1019600055939 | 1019600055939 | ✔ |
| EBO000017472 | Fără TVA | 5809.93 | 5809.93 | ✔ |
| EBO000017472 | TVA | 1161.98 | 1161.98 | ✔ |
| EBO000017472 | Total | 6971.91 | 6971.91 | ✔ |
Furnizor: I.C.S. "AD AUTO TOTAL" S.R.L. | IDNO 1011600029422 | TVA 0404656 | SEC.CIOCANA Mesterul Manole nr.6 bl.1 | MD28MO2224ASV48563237100; data 05.11.2026, livrare 05.11.2026; rânduri: 3

## 5. Încărcarea unei facturi de ieșire (e-Factura emisă de Gristefauto)
EBK000795271.pdf: Расход (factură de ieșire), nr. EBK000795271, 03.08.2026, cumpărător AGENTIA NATIONALA ARHEOLOGICA (1012601000085), total 5934,00, TVA 0,00; Проверен
EBL000781959.pdf: Расход (factură de ieșire), nr. EBL000781959, 02.09.2026, cumpărător "CENTRUL DE SANATATE COTIUJENII MARI" I.M.S.P. (1012606000910), total 6493,00, TVA 0,00; Проверен
EBH000624694.pdf: Расход (factură de ieșire), nr. EBH000624694, 27.04.2026, cumpărător I.S. Servicii Paza MAI (1010600043506), total 11209,00, TVA 0,00; Проверен
EBK000167302.pdf: Расход (factură de ieșire), nr. EBK000167302, 13.07.2026, cumpărător I.S. Servicii Paza MAI (1010600043506), total 8615,00, TVA 0,00; Проверен
EBM000419643.pdf: Расход (factură de ieșire), nr. EBM000419643, 22.09.2026, cumpărător S.C. ImpulsProGroup S.R.L. (1007600001757), total 2515,00, TVA 0,00; Проверен

## 6. Recunoașterea PDF-urilor scanate (OCR local)
1. 24297.04.pdf: text=ocr, tip=Документ другой организации, nr=AAV9933502, data=, total=24297,04, furnizor=CONVIZIR-GRUP SRL adr.MD.2023 RM/1009605000184, cumpărător=TEHMARI GRUP S.R.L./1010600032461, rânduri=2; Требует проверки: 2 erori, 2 avert.; 
10. 1007.pdf: text=ocr, tip=Документ другой организации, nr=, data=09.05.2025, total=, furnizor=/, cumpărător=Tehmari grup SRL/, rânduri=0; Требует проверки: 1 erori, 2 avert.; 
11. 8215.pdf: text=text, tip=Документ другой организации, nr=AAV8047877, data=09.05.2025, total=15,00, furnizor=/, cumpărător=/, rânduri=3; Требует проверки: 1 erori; 
12. 1140.pdf: text=ocr, tip=Документ другой организации, nr=AM3948359, data=01.05.2025, total=1140,00, furnizor=SC Tagaer SRL RM Chisinau str.Mesager 512 ap 17/1003600078065, cumpărător=/1010600032461, rânduri=8; Требует проверки: 1 erori, 2 avert.; 
13. 520.pdf: text=ocr, tip=Документ другой организации, nr=AAV8051686, data=01.05.2025, total=520,00, furnizor=SC Tagaer SRL RM Chisinau str.Mesager 512 ap 17/1003600078065, cumpărător=/1010600032461, rânduri=3; Требует проверки: 1 erori, 2 avert.; 
14. 27772.64.pdf: text=ocr, tip=Документ другой организации, nr=AAV9932994, data=, total=, furnizor=STR.PODUL INALT 20/3 OF.2 0404830/, cumpărător=/, rânduri=2; Требует проверки: 2 erori, 2 avert.; 
14. 7188.pdf: text=ocr, tip=Документ другой организации, nr=AAW3948816, data=01.05.2025, total=7188,00, furnizor=SC Tagaer SRL RM Chisinau str.Mesager 5/2 ap 17/1003600078065, cumpărător=2. c.fJ nr.TVA 1010600032461/1010600032461, rânduri=14; Требует проверки: 1 erori, 2 avert.; 
15. 24539.03.pdf: text=ocr, tip=Документ другой организации, nr=AAV9932888, data=, total=, furnizor=/, cumpărător=/, rânduri=0; Требует проверки: 2 erori, 2 avert.; 
2. 24098.16.pdf: text=ocr, tip=Документ другой организации, nr=corVIZ1ą-, data=, total=24098,16, furnizor=/, cumpărător=/, rânduri=0; Требует проверки: 2 erori, 2 avert.; 
3. 15797.12.pdf: text=ocr, tip=Документ другой организации, nr=cowVIZ1ą-, data=, total=16797,12, furnizor=CONVIZIR.GRUP SRL/, cumpărător=TEHMARI GRUP S.R.L./, rânduri=1; Требует проверки: 2 erori, 2 avert.; 
4. 29231.36.pdf: text=ocr, tip=Документ другой организации, nr=CONVIZ1ą-, data=02.04.2025, total=, furnizor=/, cumpărător=/, rânduri=5; Требует проверки: 1 erori, 2 avert.; 
5. 7349.74.pdf: text=ocr, tip=Документ другой организации, nr=AAW4796911, data=, total=7349,74, furnizor=CONVIZIR-GRUP SRL/1009605000184, cumpărător=/, rânduri=0; Требует проверки: 2 erori, 2 avert.; 
6. 15245.pdf: text=ocr, tip=Документ другой организации, nr=AAW3948817, data=30.05.2025, total=297,00, furnizor=/, cumpărător=Ô.K./ XOA HAC 0503987/, rânduri=17; Требует проверки: 1 erori, 1 avert.; 
7. 4720.pdf: text=ocr, tip=Документ другой организации, nr=MV8049249, data=02.05.2025, total=4720,00, furnizor=SC Tagaer SRL RM Chisinau str.Mesager 512 ap 17/1003600078065, cumpărător=Tehmari grup SRL/1010600032461, rânduri=5; Требует проверки: 1 erori, 2 avert.; 
8. 5976.pdf: text=ocr, tip=Документ другой организации, nr=AAV8050585, data=, total=5460,00, furnizor=/, cumpărător=/, rânduri=3; Требует проверки: 2 erori, 1 avert.; 
9. 8765.pdf: text=ocr, tip=Документ другой организации, nr=AAV8051596, data=30.05.2025, total=7795,00, furnizor=SC Tagaer SRL RM Chisłnau str.Mesagor 512 ap 17/, cumpărător=/, rânduri=2; Требует проверки: 1 erori, 2 avert.; 

## 7. Extragerea TVA-ului
EBO000017472: cote 20; TVA pe rânduri 1161,98 = TVA total 1161,98
Счет на оплату № 10999 (prețuri cu TVA inclus): total 5419,00, TVA inclus 903,17
| Document | Câmp | În PDF | Extras | Rezultat |
|---|---|---|---|---|
| Счет 10999 | Total | 5419.00 | 5419.00 | ✔ |
| Счет 10999 | TVA inclus | 903.17 | 903.17 | ✔ |
| Счет 10999 | Tip | proforma | proforma | ✔ |

## 8. Extragerea produselor din tabele
EBF000435712: 164004395R. 164004395R *FILTRU MOTORINA-O.E. | BUC | 1 × 777,49 = 777,49 + TVA 20% 155,50 = 932,99
EBF000435712: 164004395R. 164004395R *FILTRU MOTORINA-O.E. | BUC | 1 × 777,49 = 777,49 + TVA 20% 155,50 = 932,99
EBO000017472: 306205626R. 306205626R RULMENT AMBREIAJ HIDRAULIC O E - | BUC | 1 × 1071,57 = 1071,57 + TVA 20% 214,31 = 1285,88
EBO000017472: 302055084R. 302055084R KIT AMBREIAJ [PLACA SI DISC] 16V O E - | BUC | 1 × 4061,43 = 4061,43 + TVA 20% 812,28 = 4873,71
EBO000017472: 110654876R. 110654876R BUJIE PREINCALZIRE EURO 5 - | BUC | 4 × 169,23 = 676,93 + TVA 20% 135,39 = 812,32
| Document | Câmp | În PDF | Extras | Rezultat |
|---|---|---|---|---|
| EBF000435712 | Nr. rânduri | 2 | 2 | ✔ |
| EBF000435712 | Fără TVA | 1554.98 | 1554.98 | ✔ |
| EBF000435712 | TVA | 311.00 | 311.00 | ✔ |
| EBF000435712 | Total | 1865.98 | 1865.98 | ✔ |

## 9. Verificarea totalurilor
EBO000017472 [ok] Totalul 6.971,91 = suma rândurilor.
EBO000017472 [ok] 3 rânduri: cantitate × preț, TVA și totalurile pe rânduri se verifică.
EBO000017472 [info] Firma nu este plătitoare de TVA: TVA din factură (1.161,98) se include în costul achiziției.
Total alterat 6971.19 în EBF000435712 → Suma rândurilor (1.865,98) diferă de totalul documentului (6.971,19).

## 10. Identificarea partenerilor (după codul fiscal)
[info] Furnizorul I.C.S. "AD AUTO TOTAL" S.R.L. (IDNO 1011600029422) nu există în nomenclator: va fi creat la crearea documentului.

## 12. Crearea documentelor în baza de date
Factura de intrare EBO000017472: creat automat — Factură de achiziție nr. 000001 din 05.11.2026, 6971,91
Factura de ieșire EBK000795271: creat automat — Factură de vânzare nr. 000001 din 03.08.2026, 5934,00
Extrasul 09.02.2026: creat automat — Extras bancar nr. 000001 din 02.02.2026, 22031,16; Extras bancar nr. 000002 din 03.02.2026, 4803,80; Extras bancar nr. 000003 din 05.02.2026, 10000,00; Extras bancar nr. 000004 din 06.02.2026, 70,00; Extras bancar nr. 000005 din 09.02.2026, 16065,96
Extrasul 09.02.2026 → 5 extrase (câte unul pe zi), total rânduri 52970,92
Documente cu legătura PDF (external_ref): 7; parteneri cu IDNO dublat în nomenclator: 0

## 11. Detectarea documentelor duplicate
Același fișier încărcat din nou: Același fișier (conținut identic) a fost deja încărcat: „2026_02_09_MD46AG000000022513859416_CURRENT_ACCOUNT_STATEMENT_RO.pdf”, 05.12.2026 12:50.
Extras 01.03.2026 [warning] 18 din 23 tranzacții sunt deja înregistrate (extrase care se suprapun): vor fi excluse.
Extras 01.03.2026 [warning] Extrasul „2026_02_09_MD46AG000000022513859416_CURRENT_ACCOUNT_STATEMENT_RO.pdf” (Создан) acoperă o parte din aceeași perioadă: tranzacțiile comune se înregistrează o singură dată.
Extras 01.03.2026: 23 tranzacții, dintre care 18 deja înregistrate (din extrasul 09.02.2026)
| Document | Câmp | În PDF | Extras | Rezultat |
|---|---|---|---|---|
| FT261453967383 | Tip | payment_order | payment_order | ✔ |
| FT261453967383 | Nr. | 78 | 78 | ✔ |
| FT261453967383 | Suma | 5419.00 | 5419.00 | ✔ |
| FT261453967383 | Plătitor IBAN | MD46AG000000022513859416 | MD46AG000000022513859416 | ✔ |
Beneficiar: MELITAX GRUP SRL | 1006600049406 | MD72VI022241200000229MDL; destinația: Plata pentru Marfuri/Produse confor m Factura/Cont de plata/Invoice Nr. 10999 din 25-05-2026
Ordinul de plată nr. 78: creat automat — Ordin de plată nr. 78 din 25.05.2026, 5419,00
| FT261881508700 | Nr. | 93 | 93 | ✔ |
| FT261881508700 | Suma | 18180.32 | 18180.32 | ✔ |
EBF000435712 după re-recunoaștere: Проверен

## 13. Afișarea documentelor în jurnalele existente
Jurnal: Extras bancar nr. 000001 din 02.02.2026 | ALEXCON SERVICE S.R.L. (+1) | 22031,16 | necontabilizat | Import PDF: 2026_02_09_MD46AG000000022513859416_CURRENT_ACCOUNT_STATEMENT_RO.pdf
Jurnal: Extras bancar nr. 000002 din 03.02.2026 | Leca Auto SRL | 4803,80 | necontabilizat | Import PDF: 2026_02_09_MD46AG000000022513859416_CURRENT_ACCOUNT_STATEMENT_RO.pdf
Jurnal: Extras bancar nr. 000003 din 05.02.2026 | 'BUSINESS AUTORENT' S.R.L. | 10000,00 | necontabilizat | Import PDF: 2026_02_09_MD46AG000000022513859416_CURRENT_ACCOUNT_STATEMENT_RO.pdf
Jurnal: Extras bancar nr. 000004 din 06.02.2026 |  | 70,00 | necontabilizat | Import PDF: 2026_02_09_MD46AG000000022513859416_CURRENT_ACCOUNT_STATEMENT_RO.pdf
Jurnal: Extras bancar nr. 000005 din 09.02.2026 | AUTOMALL S.R.L. (+2) | 16065,96 | necontabilizat | Import PDF: 2026_02_09_MD46AG000000022513859416_CURRENT_ACCOUNT_STATEMENT_RO.pdf
Jurnal: Ordin de plată nr. 78 din 25.05.2026 | MELITAX GRUP SRL | 5419,00 | necontabilizat | Import PDF: FT261453967383_1_payment_order.pdf
Jurnal: Factură de vânzare nr. 000001 din 03.08.2026 | AGENTIA NATIONALA ARHEOLOGICA | 5934,00 | necontabilizat | Import PDF: EBK000795271.pdf; factura EBK000795271 din 03.08.2026
Jurnal: Factură de achiziție nr. 000001 din 05.11.2026 | I.C.S. "AD AUTO TOTAL" S.R.L. | 6971,91 | necontabilizat | Import PDF: EBO000017472.pdf; factura EBO000017472 din 05.11.2026

## 14. Deschiderea PDF-ului original din documentul contabil
Documentul 000001 → importul 01a245d3-c6f5-72b0-b850-c482ede02e12 → PDF original identic octet cu octet; pagina 1 randată 595×841 px

## 15. Confirmarea și contabilizarea documentelor
Operatorul (fără dreptul de contabilizare) este refuzat la „Провести”.
Factura de intrare EBO000017472: Проведен (Проведен)
Factura de ieșire EBK000795271: Проведен (Проведен)
Extrasul 09.02.2026: Проведен (5) (Проведен)
Ordinul de plată nu se contabilizează (plata se înregistrează din extras) — refuz corect.
Balanța de verificare 2026: rulaj debit 65876,83 = rulaj credit 65876,83

## 16. Gestionarea documentelor incomplete și a erorilor
Ciornă e-Factura fără număr: Factura nu are serie și număr: este o ciornă e-Factura neînregistrată la SFS și nu poate fi înregistrată în contabilitate.
Crearea documentului din ciornă: refuzată — Documentul are erori care trebuie corectate înainte de creare:
Extrasul altei firme (2026_03_01_MD55AG000000022513561561_CURRENT_ACCOUNT_STATEMENT_RO.pdf): Документ другой организации; Documentul nu aparține firmei curente: Extrasul aparține titularului ALEXCON SERVICE S.R.L. (IDNO 1014600037671, IBAN MD55AG000000022513561561), nu firmei curente.
Fișier care nu este PDF: „x.pdf” nu este un fișier PDF.
Utilizatorul cu drept doar de vizualizare: nu poate încărca și nu poate deschide PDF-urile (refuz).
Importul cu documente create nu se poate șterge și nu se poate re-recunoaște (PDF-ul original rămâne).
Jurnalul de audit (pdf_import): create_documents=4, open_file=2, post_documents=3, recognize=31, upload=30, verify=37

Comparații câmp cu câmp: 28 corecte, 0 diferențe.
