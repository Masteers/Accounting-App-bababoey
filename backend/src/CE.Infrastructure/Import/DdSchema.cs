using System.Text;

namespace CE.Infrastructure.Import;

/// <summary>
/// Dicționarul de date al infobazei 1C 7.7 (1Cv7.DD, text cp1251, necriptat în toate generațiile):
/// tabelele (SCnnn = nomenclatoare, DHnnn = documente) cu numele lor și coloanele SPnnn cu numele atributelor.
/// Permite importul și din configurațiile la care 1Cv7.MD este criptat.
/// </summary>
public sealed class DdSchema
{
    public sealed record Table(string Name, string Descr, IReadOnlyDictionary<string, string> Attributes);

    public IReadOnlyDictionary<string, Table> Tables { get; }

    private DdSchema(Dictionary<string, Table> tables) => Tables = tables;

    public static DdSchema Load(string folder)
    {
        var file = Directory.EnumerateFiles(folder).FirstOrDefault(f => string.Equals(Path.GetFileName(f), "1Cv7.DD", StringComparison.OrdinalIgnoreCase));
        var tables = new Dictionary<string, Table>(StringComparer.OrdinalIgnoreCase);
        if (file is null) return new DdSchema(tables);
        string? name = null, descr = null;
        var attrs = new Dictionary<string, string>(StringComparer.Ordinal);
        void Flush() { if (name is not null) tables[name] = new Table(name, descr ?? "", attrs); }
        using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var r = new StreamReader(fs, DbfReader.Cp1251);
        while (r.ReadLine() is { } line)
        {
            if (line.StartsWith("T=", StringComparison.Ordinal))
            {
                Flush();
                var p = line[2..].Split('|');
                name = p[0].Trim();
                descr = p.Length > 1 ? p[1].Trim() : "";
                attrs = new Dictionary<string, string>(StringComparer.Ordinal);
            }
            else if (line.StartsWith("F=", StringComparison.Ordinal) && name is not null)
            {
                var p = line[2..].Split('|');
                if (p.Length > 1 && p[1].Trim() is { } d && d.StartsWith("(P)", StringComparison.Ordinal))
                    attrs.TryAdd(d[3..].Trim(), p[0].Trim());
            }
        }
        Flush();
        return new DdSchema(tables);
    }

    /// <summary>Nomenclatoarele: tabel SCnnn → numele nomenclatorului (fără prefixul „Справочник ”; poate fi trunchiat la ~30 caractere).</summary>
    public IEnumerable<(string Table, string Catalog)> Catalogs =>
        Tables.Values.Where(t => t.Descr.StartsWith("Справочник ", StringComparison.Ordinal)).Select(t => (t.Name, t.Descr["Справочник ".Length..].Trim()));

    /// <summary>Tipurile de documente: id (din DHnnn) → numele documentului.</summary>
    public Dictionary<long, string> Documents =>
        Tables.Values.Where(t => t.Descr.StartsWith("Документ ", StringComparison.Ordinal) && t.Name.StartsWith("DH", StringComparison.OrdinalIgnoreCase)
                                 && long.TryParse(t.Name[2..], out _))
            .ToDictionary(t => long.Parse(t.Name[2..]), t => t.Descr["Документ ".Length..].Trim());

    /// <summary>Coloana primului atribut găsit dintre numele date (potrivire exactă, apoi după prefix — numele pot fi trunchiate).</summary>
    public string? Column(string table, params string[] names)
    {
        if (!Tables.TryGetValue(table, out var t)) return null;
        foreach (var n in names) if (t.Attributes.TryGetValue(n, out var c)) return c;
        foreach (var n in names)
        {
            var hit = t.Attributes.FirstOrDefault(kv => n.StartsWith(kv.Key, StringComparison.Ordinal) && kv.Key.Length >= 8);
            if (hit.Value is not null) return hit.Value;
        }
        return null;
    }
}
