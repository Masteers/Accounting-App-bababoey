#!/usr/bin/env python3
"""
extract_md.py — READ-ONLY extractor for 1C:Enterprise 7.7 configuration files (1Cv7.MD).

Opens the OLE compound file in read-only mode, decodes the "Main MetaData Stream"
(plain-text variant with a short binary header) and writes:
  * <out>/metadata.json         full parsed tree
  * <out>/*.md                  human-readable summaries (constants, catalogs,
                                documents, journals, enums, reports, chart of accounts,
                                subconto kinds)

The original file is never modified.  Requires: olefile.

Usage:  python3 -I extract_md.py "<path to 1Cv7.MD>" <output dir>
"""
import json
import os
import sys

import olefile

TYPE_NAMES = {
    'S': 'Строка', 'N': 'Число', 'D': 'Дата', 'B': 'Справочник', 'O': 'Документ',
    'E': 'Перечисление', 'T': 'Счет', 'U': 'Неопределенный', 'K': 'ВидСубконто',
    'P': 'ПланСчетов', 'A': 'ВидРасчета',
}


def parse(s):
    i, n = 0, len(s)

    def skip():
        nonlocal i
        while i < n and s[i] in ' \r\n\t,':
            i += 1

    def val():
        nonlocal i
        skip()
        if s[i] == '{':
            i += 1
            lst = []
            while True:
                skip()
                if s[i] == '}':
                    i += 1
                    return lst
                lst.append(val())
        if s[i] == '"':
            i += 1
            out = []
            while True:
                j = s.index('"', i)
                out.append(s[i:j])
                i = j + 1
                if i < n and s[i] == '"':
                    out.append('"')
                    i += 1
                else:
                    return ''.join(out)
        j = i
        while s[j] not in ',}\r\n':
            j += 1
        v = s[i:j]
        i = j
        return v

    skip()
    return val()


def read_metadata(md_path):
    ole = olefile.OleFileIO(md_path)  # read-only by default
    raw = ole.openstream('Metadata/Main MetaData Stream').read()
    start = raw.find(b'{\r\n{"MainDataContDef"')
    if start < 0:
        raise SystemExit('Metadata stream is not in plain-text form (encrypted/legacy variant).')
    return parse(raw[start:].decode('cp1251', 'replace'))


def sections(tree):
    out = {}
    for x in tree:
        if isinstance(x, list) and x and isinstance(x[0], str) and not x[0].isdigit():
            out[x[0]] = x[1:]
    return out


def sub(node, name):
    for z in node:
        if isinstance(z, list) and z and z[0] == name:
            return z[1:]
    return []


def scalars(node):
    return [z for z in node if not isinstance(z, list)]


def build_index(sec):
    idx = {}
    for c in sec.get('SbCnts', []):
        idx[c[0]] = 'Справочник.' + c[1]
    for d in sec.get('Documents', []):
        idx[d[0]] = 'Документ.' + d[1]
    for e in sec.get('EnumList', []):
        idx[e[0]] = 'Перечисление.' + e[1]
    buh = sec.get('Buh', [[]])[0]
    for p in sub(buh, 'Plans'):
        idx[p[0]] = 'ПланСчетов.' + p[1]
    for k in sub(buh, 'SbKind'):
        idx[k[0]] = 'ВидСубконто.' + k[1]
    return idx


def ftype(f, idx):
    t = f[4]
    name = TYPE_NAMES.get(t, t)
    if t == 'N':
        return f'{name}({f[5]},{f[6]})'
    if t == 'S':
        return f'{name}({f[5]})'
    if t in 'BOETK' and len(f) > 7 and f[7] not in ('0', ''):
        return idx.get(f[7], f'{name}#{f[7]}')
    return name


def md_table(rows, header):
    lines = ['| ' + ' | '.join(header) + ' |', '|' + '---|' * len(header)]
    for r in rows:
        lines.append('| ' + ' | '.join(str(c).replace('|', '/') for c in r) + ' |')
    return '\n'.join(lines)


def main():
    md_path, out = sys.argv[1], sys.argv[2]
    os.makedirs(out, exist_ok=True)
    tree = read_metadata(md_path)
    json.dump(tree, open(os.path.join(out, 'metadata.json'), 'w'), ensure_ascii=False)
    sec = sections(tree)
    idx = build_index(sec)
    src = f'> Sursă: `{md_path}` (extras automat, read-only, de `scripts/analysis/extract_md.py`).\n'

    # Constants
    rows = [(c[0], c[1], c[2], ftype(c, idx), 'da' if c[-1] == '1' else '') for c in sec.get('Consts', [])]
    with open(os.path.join(out, 'constants.md'), 'w') as f:
        f.write('# Константы (constante) — configurația 1C 7.7\n\n' + src + '\n')
        f.write(md_table(rows, ['ID', 'Identificator', 'Descriere', 'Tip', 'Periodică?']) + '\n')

    # Catalogs
    with open(os.path.join(out, 'catalogs.md'), 'w') as f:
        f.write('# Справочники (nomenclatoare) — configurația 1C 7.7\n\n' + src + '\n')
        f.write(f'Total: {len(sec.get("SbCnts", []))} nomenclatoare.\n\n')
        for c in sec.get('SbCnts', []):
            s = scalars(c)
            owner = idx.get(s[4], '') if s[4] != '0' else ''
            f.write(f'## {c[1]} (SC{c[0]})\n\n')
            f.write(f'- Sinonim: {c[2]}  \n- Lungime cod: {s[5]}, lungime denumire: {s[9]}, niveluri: {s[6]}'
                    + (f', proprietar: {owner}' if owner else '') + '\n\n')
            params = sub(c, 'Params')
            if params:
                f.write(md_table([(p[0], p[1], p[2], ftype(p, idx), 'periodic' if p[8] == '1' else '')
                                  for p in params], ['ID', 'Atribut', 'Descriere', 'Tip', '']) + '\n\n')

    # Documents
    with open(os.path.join(out, 'documents.md'), 'w') as f:
        f.write('# Документы (documente) — configurația 1C 7.7\n\n' + src + '\n')
        f.write(f'Total: {len(sec.get("Documents", []))} tipuri de documente.\n\n')
        for d in sec.get('Documents', []):
            f.write(f'## {d[1]} (DH{d[0]})\n\n- Sinonim: {d[2]}; lungime număr: {d[4]}\n\n')
            hf, tf = sub(d, 'Head Fields'), sub(d, 'Table Fields')
            if hf:
                f.write('**Antet:**\n\n' + md_table([(p[0], p[1], p[2], ftype(p, idx)) for p in hf],
                                                   ['ID', 'Câmp', 'Descriere', 'Tip']) + '\n\n')
            if tf:
                f.write('**Parte tabelară:**\n\n' + md_table([(p[0], p[1], p[2], ftype(p, idx)) for p in tf],
                                                            ['ID', 'Câmp', 'Descriere', 'Tip']) + '\n\n')

    # Journals
    with open(os.path.join(out, 'journals.md'), 'w') as f:
        f.write('# Журналы документов (jurnale) — configurația 1C 7.7\n\n' + src + '\n')
        f.write(md_table([(j[0], j[1], j[2]) for j in sec.get('Journalisters', [])],
                         ['ID', 'Identificator', 'Sinonim']) + '\n')

    # Enums
    with open(os.path.join(out, 'enums.md'), 'w') as f:
        f.write('# Перечисления (enumerări) — configurația 1C 7.7\n\n' + src + '\n')
        for e in sec.get('EnumList', []):
            vals = sub(e, 'EnumVal')
            f.write(f'- **{e[1]}**: ' + ', '.join(v[1] for v in vals) + '\n')

    # Reports & processings
    with open(os.path.join(out, 'reports.md'), 'w') as f:
        f.write('# Отчеты / Обработки (rapoarte și procesări) — configurația 1C 7.7\n\n' + src + '\n')
        f.write('## Rapoarte (ReportList)\n\n' + ', '.join(r[1] for r in sec.get('ReportList', [])) + '\n\n')
        f.write('## Procesări (CalcVars)\n\n' + ', '.join(r[1] for r in sec.get('CalcVars', [])) + '\n')

    # Chart of accounts
    buh = sec.get('Buh', [[]])[0]
    kinds = {k[0]: k for k in sub(buh, 'SbKind')}
    with open(os.path.join(out, 'subconto_kinds.md'), 'w') as f:
        f.write('# Виды субконто (tipuri de analitică) — configurația 1C 7.7\n\n' + src + '\n')
        f.write(md_table([(k[0], k[1], ftype(k, idx)) for k in kinds.values()], ['ID', 'Vid subconto', 'Tip valoare']) + '\n')
    act = {'1': 'A', '2': 'P', '3': 'A/P'}
    with open(os.path.join(out, 'chart_of_accounts.md'), 'w') as f:
        f.write('# План счетов (planul de conturi) — configurația 1C 7.7\n\n' + src + '\n')
        f.write('Coloane: Tip = A (activ) / P (pasiv) / A/P (activ-pasiv); Val = evidență valutară; '
                'Cant = evidență cantitativă; Grup = are subconturi.\n\n')
        for p in sub(buh, 'Plans'):
            accs = sub(p, 'Accounts')
            f.write(f'## Plan: {p[1]} ({p[2]}), mască cod `{p[4]}` — {len(accs)} conturi\n\n')
            rows = []
            for a in accs:
                sc = sub(a, 'AccSbCnts')
                scn = ', '.join(kinds[s[10]][1] if s[10] in kinds else s[10] for s in sc)
                rows.append((a[4], a[2], act.get(a[9], a[9]), 'x' if a[5] == '1' else '',
                             'x' if a[6] == '1' else '', 'x' if a[8] == '1' else '', scn))
            f.write(md_table(rows, ['Cod', 'Denumire', 'Tip', 'Val', 'Cant', 'Grup', 'Subconto']) + '\n\n')

    print('OK:', {k: len(v) for k, v in sec.items()})


if __name__ == '__main__':
    main()
