# MCP_RESEARCH — studiul serverelor MCP pentru 1C și ce s-a reutilizat

Surse: paginile README ale depozitelor (citite la 01.12.2026). Nu a fost instalat și nu a fost conectat niciun server la vreo bază.

| Proiect | Limbaj | Licență | Platformă 1C (declarată) | Conectarea la 1C | Instrumente principale | Scriere / siguranță |
|---|---|---|---|---|---|---|
| feenlace/mcp-1c | Go (un singur executabil) | MIT | 8.3.10+ și 8.5.x (minim 8.3.10) | serviciu HTTP într-o extensie a bazei (`MCP_HTTPService`); mod offline din descărcarea configurației (DumpConfigToFiles); variantă EPF | 19: arborele metadatelor, structura obiectelor/formelor, schema registrelor, căutare în cod BSL, `execute_query` (doar SELECT), `validate_query`, jurnalul de evenimente, sintaxă BSL | fără instrumente de modificare a datelor; Basic auth; limită de răspuns |
| ROCTUP/1c-mcp-toolkit | Python (FastAPI) + procesare externă .epf | GPL-3.0 | 8.2.13+ / 8.3.25 | server HTTP pornit din procesarea externă în clientul 1C (fără COM, fără publicare) sau proxy cu long-polling | `execute_query`, `execute_code`, `get_metadata`, căutarea referințelor, drepturi, sintaxă BSL, captură de ecran | `execute_code` rulează cod arbitrar; listă neagră configurabilă, mod de aprobare, token opțional (implicit fără autentificare), anonimizare |
| skiddgoddamn/1c-mcp | TypeScript (Node ≥ 18) | MIT | 8.3 | serviciu HTTP „mcp” într-o extensie construită de utilizator după contractul descris | metadate, obiecte, interogări, liste de documente, mișcările registrelor, `document_diagnose`, `document_check_fill`; scriere: `object_update`, `document_post` | scrierea doar cu `ONEC_ALLOW_WRITE=1`; diagnosticul contabilizează de probă într-o tranzacție anulată |
| GePi/1c-mcp-server | Python + extensie BSL | nedeclarată | nedeclarată (notă despre 8.3.24+) | serviciu HTTP `мсп_HTTP` (query / exec) | `1c_query`, `1c_exec` | `exec` rulează BSL arbitrar prin `Выполнить()`; „fără garanții de securitate”, doar pe bază de test |
| DitriXNew/MCP-DB-Client | C++17 (componentă nativă) + Rust | MIT | nedeclarată | procesare externă + componentă nativă cu server HTTP local | cadru: status, interogări, `execute`/`evaluate`, căutare | `execute` distructiv; token opțional, validarea originii, limitare de rată |

## Concluzii

1. **Niciun proiect nu suportă 1C:Предприятие 7.7.** Toate presupun platforma 8.x (servicii HTTP, extensii, procesări externe .epf, limbajul de interogări 8.x, BSL). Bazele 7.7 din `contabilitate 2012` (DBF + 1Cv7.MD) nu pot fi conectate la ele. Nu au fost instalate și nu au fost folosite pe sursele originale.
2. **Ce s-a reutilizat — ideile, nu codul:**
   - separarea strictă a instrumentelor de citire de cele de scriere și scrierea dezactivată implicit (skiddgoddamn, feenlace);
   - un instrument de **diagnostic al documentului** (skiddgoddamn `document_diagnose`) → în serverul nostru `diagnose_document` (stare ↔ înregistrări, sume, conturi-grup, perioada închisă, clasificarea pe jurnal);
   - descoperirea metadatelor și interogările doar-citire (feenlace) → `list_documents`, `get_document`, `trial_balance` peste schema noastră;
   - autentificarea legată de un utilizator cu drepturi limitate (GePi, feenlace) → `--as <login>` cu drepturile utilizatorului.
3. **Ce nu s-a reutilizat:** executarea de cod arbitrar (`execute_code`, `1c_exec`, `execute`) — risc de securitate fără beneficiu pentru o aplicație care nu e 1C; licența GPL-3.0 (ROCTUP) ar impune condiții asupra codului nostru.
4. **Pentru analiza configurației 1C 7.7** proiectul folosește propriile scripturi read-only (`scripts/analysis/extract_md.py`, cititorul DBF din importator) — echivalentul „descoperirii metadatelor” pentru 7.7.

## Serverul MCP al aplicației (D-072)

`ContabilitateEnterprise --mcp --as <login>` — transport stdio (JSON-RPC 2.0, un mesaj pe linie), protocolul `2025-06-18`. Instrumente (toate doar-citire, adnotate `readOnlyHint`): `list_companies`, `list_documents`, `get_document`, `trial_balance`, `diagnose_document`, `tax_declarations`. Exemplu de configurare pentru Claude Code:

```json
{ "mcpServers": { "contabilitate": { "command": "/cale/ContabilitateEnterprise", "args": ["--mcp", "--as", "auditor1"] } } }
```

Securitatea: `MCP_SECURITY.md`.
