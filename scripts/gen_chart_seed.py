"""Generează migrations/0003_chart_template_rm.sql din research/metadata/chart_of_accounts_ro.csv.

Sursa CSV: planul de conturi din configurația 1C 7.7 (Baza Curată Copy, 1SACCS + SP9780), extras read-only.
Rulați o singură dată; migrările aplicate nu se mai modifică (vezi migrations/README.md).
Utilizare: python3 scripts/gen_chart_seed.py
"""
import csv
import pathlib
import re
import sys

ROOT = pathlib.Path(__file__).resolve().parents[1]
SRC = ROOT / "research/metadata/chart_of_accounts_ro.csv"
OUT = ROOT / "migrations/0003_chart_template_rm.sql"

SUBCONTO = {
    "Контрагенты": "counterparty", "Договора": "contract", "Номенклатура": "item", "Материалы": "material",
    "МБП": "low_value_item", "ОсновныеСредства": "fixed_asset", "НематериальныеАктивы": "intangible",
    "ЗемельныеУчастки": "land", "Сотрудники": "employee", "Подотчетники": "accountable",
    "Подразделения": "department", "Банки": "bank_account", "ЭлементыЗатрат": "cost_element",
    "Доходы": "income", "Налоги": "tax", "Фонды": "fund", "Акционеры": "shareholder",
    "ВидыИнвестиций": "investment_type", "ГодФормирования": "formation_year", "СтавкиНДС": "vat_rate",
    "Автомобили": "vehicle", "ШиныИАкумуляторы": "tires_batteries", "ШиныИАккумуляторы": "tires_batteries",
    "ТекущРасхБудущихПериодов": "deferred_expense", "БланкиСтрОтч": "strict_form", "Универсальное": "universal",
}


def q(s):
    return "null" if s is None or s == "" else "'" + s.replace("'", "''") + "'"


def sort_key(code):
    return ".".join(p.zfill(4) if p.isdigit() else "~" + p for p in code.split("."))


def main():
    rows = list(csv.DictReader(SRC.open(encoding="utf-8")))
    codes = {r["cod"] for r in rows}
    out = [
        "-- 0003_chart_template_rm.sql — GENERAT de scripts/gen_chart_seed.py; nu se editează manual.",
        "-- Sursa: planul de conturi al configurației 1C 7.7 (Baza Curată Copy, 2022), conform Planului general",
        "-- de conturi contabile al RM (Ordinul MF nr. 119/2013). Denumirile RO/RU sunt cele din configurație.",
        "-- Conturile fără denumire în configurație primesc denumirea rusă sau „(fără denumire în sursă)”.",
        "",
        "insert into acc.chart_template (code, parent_code, name_ro, name_ru, kind, is_currency, is_quantity,",
        "                                is_off_balance, is_group, level, sc1, sc2, sc3, sort_key) values",
    ]
    values = []
    for r in sorted(rows, key=lambda r: (int(r["nivel"]), sort_key(r["cod"]))):
        code = r["cod"]
        parent = code.rsplit(".", 1)[0] if "." in code else None
        if parent and parent not in codes:
            sys.exit(f"părinte lipsă pentru {code}")
        name_ro = (r["denumire_ro"] or "").strip() or (r["denumire_ru"] or "").strip() or "(fără denumire în sursă)"
        sc = [SUBCONTO[x] if x else None for x in (r["subconto1"], r["subconto2"], r["subconto3"])]
        for x, raw in zip(sc, (r["subconto1"], r["subconto2"], r["subconto3"])):
            if raw and x is None:
                sys.exit(f"subconto necunoscut {raw}")
        values.append("    ({}, {}, {}, {}, '{}', {}, {}, {}, {}, {}, {}, {}, {}, {})".format(
            q(code), q(parent), q(name_ro), q((r["denumire_ru"] or "").strip()), r["tip"],
            "true" if r["valutar"] == "1" else "false", "true" if r["cantitativ"] == "1" else "false",
            "true" if r["o_singura_parte"] == "1" else "false", "true" if r["grup"] == "1" else "false",
            int(r["nivel"]), q(sc[0]), q(sc[1]), q(sc[2]), q(sort_key(code))))
    out.append(",\n".join(values) + ";")
    out.append("")
    out.append("""-- Copiază șablonul în planul de conturi al unei firme (doar dacă firma nu are încă conturi).
create function acc.copy_chart_template(p_company uuid) returns integer
    language plpgsql as
$$
declare n integer;
begin
    if exists (select 1 from acc.account where company_id = p_company) then
        return 0;
    end if;
    insert into acc.account (id, company_id, code, parent_id, name_ro, name_ru, kind, is_currency, is_quantity,
                             is_off_balance, is_group, sort_key)
    select gen_random_uuid(), p_company, code, null, name_ro, nullif(name_ru, ''), kind, is_currency, is_quantity,
           is_off_balance, is_group, sort_key
      from acc.chart_template;
    get diagnostics n = row_count;
    update acc.account a set parent_id = p.id
      from acc.chart_template t join acc.account p on p.company_id = p_company and p.code = t.parent_code
     where a.company_id = p_company and t.code = a.code;
    insert into acc.account_subconto (account_id, position, kind_code)
    select a.id, s.pos, s.kind
      from acc.account a join acc.chart_template t on t.code = a.code
      cross join lateral (values (1, t.sc1), (2, t.sc2), (3, t.sc3)) s(pos, kind)
     where a.company_id = p_company and s.kind is not null;
    return n;
end;
$$;
""")
    OUT.write_text("\n".join(out), encoding="utf-8")
    print(f"{len(values)} conturi -> {OUT}")


if __name__ == "__main__":
    main()
