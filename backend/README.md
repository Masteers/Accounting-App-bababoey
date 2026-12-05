# backend

| Proiect | Rol |
|---|---|
| `src/CE.Platform` | Tipuri de domeniu fără dependențe: Company, AppUser, perioade, drepturi/roluri, hash parole, excepții |
| `src/CE.Application` | Contractele serviciilor (ICompanyService, IUserService, IPeriodService, INumberingService, ICompanySettingService, IAuditQuery) și `AppSession` (utilizator, firmă curentă, dată de lucru) |
| `src/CE.Infrastructure` | PostgreSQL (Npgsql + Dapper): runner de migrări, implementarea serviciilor, scriere în audit în aceeași tranzacție; `Accounting/` — plan de conturi, analitică, motorul de postare, operația manuală, rapoarte |
| `tests/CE.Tests` | Teste de integrare pe PostgreSQL 17 real (Testcontainers) |

Nucleul contabil (Etapa 2) stă deocamdată în `CE.Platform/Accounting`, `CE.Platform/Documents` și `CE.Infrastructure/Accounting`; separarea în proiectele `CE.Accounting`, `CE.Modules.*`, `CE.Reports` din ARCHITECTURE §3 se face când apar modulele (Etapa 4+), ca să nu existe proiecte goale.
