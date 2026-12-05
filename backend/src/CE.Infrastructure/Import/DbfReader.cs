using System.Globalization;
using System.Text;

namespace CE.Infrastructure.Import;

/// <summary>
/// Cititor minimal, doar pentru citire, al fișierelor DBF (dBase III / FoxPro) folosite de 1C:Предприятие 7.7.
/// Fișierul se deschide cu FileShare.ReadWrite și FileAccess.Read: sursa nu este niciodată modificată.
/// </summary>
public sealed class DbfReader
{
    public sealed record Field(string Name, char Type, int Length, int Decimals, int Offset);

    static DbfReader() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public static Encoding Cp1251 => Encoding.GetEncoding(1251);

    public IReadOnlyList<Field> Fields { get; }
    public int RecordCount { get; }
    private readonly string _path;
    private readonly int _headerLength, _recordLength;

    public DbfReader(string path)
    {
        _path = path;
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var h = new byte[32];
        fs.ReadExactly(h);
        RecordCount = BitConverter.ToInt32(h, 4);
        _headerLength = BitConverter.ToUInt16(h, 8);
        _recordLength = BitConverter.ToUInt16(h, 10);
        var fields = new List<Field>();
        var offset = 1;   // primul octet al înregistrării = marcajul de ștergere
        var d = new byte[32];
        while (fs.Position < _headerLength - 1)
        {
            fs.ReadExactly(d, 0, 1);
            if (d[0] == 0x0D) break;
            fs.ReadExactly(d, 1, 31);
            var name = Encoding.ASCII.GetString(d, 0, 11).TrimEnd('\0', ' ');
            var f = new Field(name, (char)d[11], d[16], d[17], offset);
            offset += f.Length;
            fields.Add(f);
        }
        Fields = fields;
    }

    public static bool Exists(string folder, string table) => Find(folder, table) is not null;

    /// <summary>Caută fișierul indiferent de majuscule (pe Linux numele contează).</summary>
    public static string? Find(string folder, string table) =>
        Directory.EnumerateFiles(folder, "*", SearchOption.TopDirectoryOnly)
            .FirstOrDefault(f => string.Equals(Path.GetFileName(f), table + ".DBF", StringComparison.OrdinalIgnoreCase));

    public static DbfReader Open(string folder, string table) =>
        new(Find(folder, table) ?? throw new FileNotFoundException($"Lipsește tabelul {table}.DBF în {folder}"));

    /// <summary>Înregistrările nemarcate ca șterse, ca dicționar câmp → text (fără spațiile de completare).</summary>
    public IEnumerable<Dictionary<string, string>> Rows()
    {
        var enc = Cp1251;
        using var fs = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        fs.Position = _headerLength;
        var buf = new byte[_recordLength];
        for (var i = 0; i < RecordCount; i++)
        {
            if (fs.Read(buf, 0, _recordLength) < _recordLength) yield break;
            if (buf[0] == (byte)'*') continue;
            var row = new Dictionary<string, string>(Fields.Count, StringComparer.Ordinal);
            foreach (var f in Fields)
                row[f.Name] = enc.GetString(buf, f.Offset, f.Length).Trim();
            yield return row;
        }
    }

    public static decimal Num(string s) =>
        string.IsNullOrWhiteSpace(s) ? 0m : decimal.Parse(s, NumberStyles.Number, CultureInfo.InvariantCulture);

    /// <summary>Data DBF (yyyyMMdd); null dacă e goală.</summary>
    public static DateOnly? Date(string s) =>
        s.Length == 8 && DateOnly.TryParseExact(s, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

    /// <summary>Identificatorii 1C sunt numere în baza 36 aliniate la dreapta.</summary>
    public static long Base36(string s)
    {
        long v = 0;
        foreach (var ch in s.Trim().ToUpperInvariant())
            v = v * 36 + (char.IsDigit(ch) ? ch - '0' : ch - 'A' + 10);
        return v;
    }
}
