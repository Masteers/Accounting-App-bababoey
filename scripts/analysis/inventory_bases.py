#!/usr/bin/env python3
"""
inventory_bases.py — READ-ONLY inventory of all 1C:Enterprise 7.7 DBF infobases under a root folder.

For every folder containing 1Cv7.MD + 1SCONST.DBF it reports:
  * configuration size/date (identifies the configuration "generation")
  * company constants (name, fiscal code, IDNO, VAT code, address, bank account, VAT payer flag)
  * counts: documents in 1SJOURN, accounting entries in 1SENTRY, accounts in 1SACCS,
    counterparties (SC488), employees (SC512), nomenclature (SC656)
  * date range of documents

Writes a JSON file and a Markdown table.  Original files are opened read-only and never modified.
Requires: dbfread.

Usage:  python3 -I inventory_bases.py <root> <out.json> <out.md>
"""
import datetime as dt
import json
import os
import sys

from dbfread import DBF

# Constant IDs from the decoded metadata of the 2018/2022 configuration (see research/metadata/constants.md)
CONSTS = {
    'name': 1869, 'fiscal_code': 2665, 'vat_code': 3790, 'idno': 6260, 'legal_address': 1871,
    'address': 2669, 'vat_payer': 6449, 'bank_code': 5958, 'bank_account': 5959, 'registered': 2664,
}
# Older configuration lineage (2007-2015 bases, metadata stream encrypted).  IDs identified
# empirically by inspecting 1SCONST values (name/fiscal code/VAT code/legal address).
CONSTS_OLD = {'name': 12, 'fiscal_code': 13, 'vat_code': 14, 'legal_address': 15}
COUNT_TABLES = {'counterparties': 'SC488', 'employees': 'SC512', 'nomenclature': 'SC656',
                'accounts': '1SACCS', 'entries': '1SENTRY', 'documents': '1SJOURN'}


def b36(n):
    s = ''
    while n:
        n, r = divmod(n, 36)
        s = '0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ'[r] + s
    return s


def find(folder, name):
    for f in os.listdir(folder):
        if f.lower() == name.lower():
            return os.path.join(folder, f)
    return None


def dbf(folder, name):
    p = find(folder, name + '.DBF')
    if not p:
        return None
    return DBF(p, encoding='cp1251', char_decode_errors='replace', ignore_missing_memofile=True, load=False)


def read_consts(folder):
    """Return the latest value of each known constant; long strings are split in PARTNO chunks."""
    t = dbf(folder, '1SCONST')
    if t is None:
        return {}
    chunks = {}
    for r in t:
        if r['OBJID'].strip() != '0':
            continue
        key = (r['ID'].strip(), r['DATE'] or dt.date(1, 1, 1), r['TIME'] or '')
        chunks.setdefault(key, []).append((r['PARTNO'], r['VALUE']))
    values = {}
    for (cid, d, tm), parts in chunks.items():
        v = ''.join(x[1] for x in sorted(parts)).strip()
        if cid not in values or (d, tm) >= values[cid][0]:
            values[cid] = ((d, tm), v)
    out = {}
    for mapping, gen in ((CONSTS, 'new'), (CONSTS_OLD, 'old')):
        for k, cid in mapping.items():
            v = values.get(b36(cid))
            if v and v[1] and k not in out:
                out[k] = v[1]
                out.setdefault('const_lineage', gen)
    return out


def count(folder, name):
    t = dbf(folder, name)
    if t is None:
        return None
    try:
        return sum(1 for _ in t)
    except Exception as e:  # damaged table
        return f'err:{type(e).__name__}'


def date_range(folder):
    t = dbf(folder, '1SJOURN')
    if t is None:
        return None, None
    lo = hi = None
    for r in t:
        d = r['DATE']
        if not d:
            continue
        lo = d if lo is None or d < lo else lo
        hi = d if hi is None or d > hi else hi
    return (str(lo) if lo else None), (str(hi) if hi else None)


def main():
    root, out_json, out_md = sys.argv[1:4]
    bases = []
    for r, ds, fs in os.walk(root):
        ds[:] = [d for d in ds if d.upper() != 'NEW_STRU']
        low = {f.lower() for f in fs}
        if '1cv7.md' in low and '1sconst.dbf' in low:
            md = find(r, '1Cv7.MD')
            st = os.stat(md)
            info = {'path': os.path.relpath(r, root), 'md_size': st.st_size,
                    'md_date': dt.date.fromtimestamp(st.st_mtime).isoformat()}
            info.update(read_consts(r))
            for k, tname in COUNT_TABLES.items():
                info[k] = count(r, tname)
            info['first_doc'], info['last_doc'] = date_range(r)
            bases.append(info)
            print(info['path'], info.get('name'), info['entries'], file=sys.stderr)
    bases.sort(key=lambda b: b['path'].lower())
    json.dump(bases, open(out_json, 'w'), ensure_ascii=False, indent=1)
    cols = ['path', 'name', 'fiscal_code', 'vat_payer', 'md_size', 'md_date', 'first_doc', 'last_doc',
            'documents', 'entries', 'accounts', 'counterparties', 'employees', 'nomenclature']
    with open(out_md, 'w') as f:
        f.write('# Inventarul bazelor 1C 7.7 găsite\n\n')
        f.write('> Generat automat (read-only) de `scripts/analysis/inventory_bases.py`. '
                'Valorile provin direct din fișierele DBF; câmpurile goale = constanta nu este completată '
                'sau are alt ID în configurațiile vechi.\n\n')
        f.write('| ' + ' | '.join(cols) + ' |\n|' + '---|' * len(cols) + '\n')
        for b in bases:
            f.write('| ' + ' | '.join(str(b.get(c, '') if b.get(c) is not None else '').replace('|', '/')
                                      for c in cols) + ' |\n')


if __name__ == '__main__':
    main()
