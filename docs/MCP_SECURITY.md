# MCP_SECURITY — securitatea serverului MCP al aplicației

1. **Doar citire, prin construcție.** Serverul nu are niciun instrument care să modifice date (nu există „write”, „post”, „execute”). Interogările directe rulează într-o tranzacție `READ ONLY` care se anulează la final. Celelalte instrumente folosesc serviciile aplicației doar în metodele de listare / citire.
2. **Identitate și drepturi.** Serverul pornește numai cu un utilizator existent și activ (`--as <login>`). Se aplică drepturile lui: accesul pe firme (administratorul vede tot; ceilalți doar firmele atribuite) se verifică la fiecare apel; declarațiile fiscale cer dreptul de vizualizare. Recomandare: un utilizator dedicat cu rolul **Auditor** (doar citire).
3. **Fără parolă în linia de comandă.** Ca la importul din linia de comandă, cine pornește procesul are deja acces la configurarea conexiunii la baza de date; serverul nu cere și nu stochează parole.
4. **Transport local.** Doar stdio: serverul nu deschide porturi de rețea și nu poate fi accesat de la distanță. Clientul MCP (de ex. Claude Code) îl pornește ca proces local.
5. **Date personale și fiscale.** Instrumentele întorc date contabile reale (parteneri, sume, IDNP-uri în declarații). Clientul AI primește aceste date: folosiți serverul doar cu clienți de încredere și doar pe firmele necesare (atribuire pe firme). Nu expuneți serverul unor terți.
6. **Limite.** `list_documents` întoarce cel mult 2 000 de documente pe apel; perioadele mari se împart.
7. **Erori.** Parametrii invalizi și lipsa accesului întorc erori de instrument (`isError: true`), fără detalii interne de bază de date.
8. **Extinderi viitoare cu scriere** (de ex. crearea unei ciorne de document) ar necesita: un drept separat, dezactivare implicită, confirmarea explicită a utilizatorului pentru fiecare operație, jurnalizare în audit și numai documente necontabilizate. Nu sunt implementate.
