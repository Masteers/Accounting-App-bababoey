"""Corectarea diacriticelor în denumirile românești ale conturilor (sursa 1C le are fără diacritice).

Dicționar explicit, cuvânt cu cuvânt (fără reguli ghicite); cuvintele neincluse rămân neschimbate.
Ortografia cu „â” în interiorul cuvântului (vânzări, până, dobânzi), conform normelor în vigoare și în RM.
"""
import re

WORDS = {
    "actiuni": "acțiuni", "activitati": "activități", "activitatii": "activității", "adaugata": "adăugată",
    "administrativa": "administrativă", "agricola": "agricolă", "alti": "alți", "amanuntul": "amănuntul",
    "angajatilor": "angajaților", "asigurari": "asigurări", "asigurarii": "asigurării", "asigurarile": "asigurările",
    "asigurarilor": "asigurărilor", "asistenta": "asistență", "asociatilor": "asociaților", "autofinantare": "autofinanțare",
    "bancare": "bancare", "banesti": "bănești", "bilant": "bilanț", "calamitati": "calamități", "calamitatile": "calamitățile",
    "catre": "către", "cladiri": "clădiri", "cladirilor": "clădirilor", "comerciala": "comercială",
    "constructie": "construcție", "constructii": "construcții", "constructiilor": "construcțiilor", "contabila": "contabilă",
    "contributii": "contribuții", "corectii": "corecții", "cotizatii": "cotizații", "cotizatiile": "cotizațiile",
    "creante": "creanțe", "creantele": "creanțele", "datorii": "datorii", "decontarile": "decontările",
    "deplasarile": "deplasările", "destinatia": "destinația", "destinatie": "destinație", "detinute": "deținute",
    "diferente": "diferențe", "dobinzi": "dobânzi", "dobinzile": "dobânzile", "durata": "durată", "economica": "economică",
    "entitati": "entități", "entitatii": "entității", "entitatilor": "entităților", "evaluarii": "evaluării",
    "evidenta": "evidență", "exceptia": "excepția", "exceptionale": "excepționale", "executie": "execuție",
    "expeditie": "expediție", "facilitati": "facilități", "fara": "fără", "fata": "față", "finantari": "finanțări",
    "fondatorilor": "fondatorilor", "francize": "francize", "garantie": "garanție", "garantii": "garanții",
    "iesirea": "ieșirea", "iesite": "ieșite", "imobilizari": "imobilizări", "imobilizarilor": "imobilizărilor",
    "imprumuturi": "împrumuturi", "imprumuturile": "împrumuturile", "imprumuturilor": "împrumuturilor",
    "in": "în", "inaintate": "înaintate", "incasari": "încasări", "individuala": "individuală", "infiintarea": "înființarea",
    "inregistrarea": "înregistrarea", "instalarii": "instalării", "instalatii": "instalații", "instalatiilor": "instalațiilor",
    "instrainarea": "înstrăinarea", "intoarcerea": "întoarcerea", "intreprinderi": "întreprinderi",
    "intreprinzator": "întreprinzător", "intretinerea": "întreținerea", "investitii": "investiții", "investitiilor": "investițiilor",
    "lipsurile": "lipsurile", "locatiune": "locațiune", "locuinte": "locuințe", "lucrari": "lucrări", "lucrarilor": "lucrărilor",
    "majorarii": "majorării", "marci": "mărci", "marcilor": "mărcilor", "marfuri": "mărfuri", "marfurilor": "mărfurilor",
    "masini": "mașini", "masinilor": "mașinilor", "medicala": "medicală", "mica": "mică", "microfinantare": "microfinanțare",
    "micsorarea": "micșorarea", "moneda": "monedă", "muncii": "muncii", "nationala": "națională", "neacoperita": "neacoperită",
    "neinregistrat": "neînregistrat", "neinregistrate": "neînregistrate", "nerepartizat": "nerepartizat", "neta": "netă",
    "nevarsat": "nevărsat", "obligatiuni": "obligațiuni", "obtinute": "obținute", "operatii": "operații",
    "operationala": "operațională", "operationale": "operaționale", "operational": "operațional", "operatiuni": "operațiuni",
    "operatiunilor": "operațiunilor", "organizatiilor": "organizațiilor", "parti": "părți", "participatie": "participație",
    "participatii": "participații", "partile": "părțile", "partilor": "părților", "pazei": "pazei", "pina": "până",
    "pregatire": "pregătire", "prejudiciului": "prejudiciului", "prescriptie": "prescripție", "preturilor": "prețurilor",
    "productia": "producția", "productie": "producție", "productii": "producții", "profesionala": "profesională",
    "protectia": "protecția", "protectie": "protecție", "prvind": "privind", "publica": "publică", "rascumparate": "răscumpărate",
    "realizabila": "realizabilă", "reclamatiile": "reclamațiile", "reglementari": "reglementări", "reparatia": "reparația",
    "reparatiile": "reparațiile", "reprezentanta": "reprezentanță", "retinerii": "reținerii", "retinut": "reținut",
    "retinute": "reținute", "returnarile": "returnările", "revinzarii": "revânzării", "salariale": "salariale",
    "sanctiuni": "sancțiuni", "sanctiunile": "sancțiunile", "si": "și", "societatii": "societății", "speciala": "specială",
    "stopari": "stopări", "straina": "străină", "strainatate": "străinătate", "subventii": "subvenții", "suma": "suma",
    "sumara": "sumară", "tara": "țară", "terti": "terți", "tertilor": "terților", "titularii": "titularii",
    "tranzitia": "tranziția", "unitati": "unități", "uzura": "uzura", "valuta": "valută", "vindute": "vândute",
    "vinzare": "vânzare", "vinzarea": "vânzarea", "vinzari": "vânzări", "vinzarilor": "vânzărilor", "zacaminte": "zăcăminte",
    "drepturilor": "drepturilor", "deteriorarea": "deteriorarea", "imobilizate": "imobilizate", "obligatorie": "obligatorie",
    "statutare": "statutare", "sau": "sau", "pe": "pe", "materii": "materii", "plusurile": "plusurile",
    "transmisie": "transmisie", "transportare": "transportare", "cupe": "cupe", "neachitate": "neachitate",
    "pierderi": "pierderi", "inventariere": "inventariere", "informatice": "informatice", "ambalajele": "ambalajele",
    "know": "know", "how": "how", "uri": "uri", "urilor": "urilor", "omvsd": "OMVSD", "tva": "TVA", "mf": "MF",
}


PHRASES = [("de baza", "de bază"), ("De baza", "De bază"), ("de suma", "de sumă"), ("(arenda,", "(arendă,"),
           ("ВСПОМОГАТЕЛЬНЫЙ", "Cont auxiliar")]


def fix(text: str) -> str:
    text = _fix_words(text)
    for a, b in PHRASES:
        text = text.replace(a, b)
    return text


def _fix_words(text: str) -> str:
    def repl(m):
        w = m.group(0)
        new = WORDS.get(w.lower())
        if new is None or new == w.lower():
            return w if new is None or new.isupper() is False else new
        if new.isupper():
            return new
        if w.isupper():
            return new.upper()
        if w[0].isupper():
            return new[0].upper() + new[1:]
        return new
    return re.sub(r"[A-Za-z]+", repl, text)


if __name__ == "__main__":
    # Generează migrations/0004_chart_names_ro.sql. Utilizare: python3 scripts/diacritics_ro.py
    import csv, pathlib
    root = pathlib.Path(__file__).resolve().parents[1]
    rows = list(csv.DictReader((root / "research/metadata/chart_of_accounts_ro.csv").open(encoding="utf-8")))
    q = lambda s: "'" + s.replace("'", "''") + "'"
    out = ["-- 0004_chart_names_ro.sql — GENERAT de scripts/diacritics_ro.py; nu se editează manual.",
           "-- Corectează diacriticele în denumirile românești ale conturilor (sursa 1C le avea fără diacritice).",
           "-- În planurile firmelor se schimbă doar denumirile încă identice cu cele din șablon (cele editate de utilizator rămân).",
           "create temp table chart_fix (code text primary key, old_name text, new_name text) on commit drop;",
           "insert into chart_fix values"]
    vals = []
    for r in rows:
        old = (r["denumire_ro"] or "").strip() or (r["denumire_ru"] or "").strip() or "(fără denumire în sursă)"
        new = fix(old)
        if new != old:
            vals.append(f"    ({q(r['cod'])}, {q(old)}, {q(new)})")
    out.append(",\n".join(vals) + ";")
    out.append("update acc.account a set name_ro = f.new_name from chart_fix f where a.code = f.code and a.name_ro = f.old_name;")
    out.append("update acc.chart_template t set name_ro = f.new_name from chart_fix f where t.code = f.code and t.name_ro = f.old_name;")
    (root / "migrations/0004_chart_names_ro.sql").write_text("\n".join(out) + "\n", encoding="utf-8")
    print(len(vals), "denumiri corectate -> migrations/0004_chart_names_ro.sql")
