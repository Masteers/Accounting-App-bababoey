using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media;

namespace CE.Desktop.Ui;

/// <summary>
/// Pictograme mici (16×16) desenate vectorial, în spiritul barelor de instrumente clasice Windows.
/// Desen propriu (nu sunt resurse 1C). Fiecare pictogramă = straturi (geometrie, umplere, contur).
/// </summary>
public static class Icons
{
    private sealed record Layer(string Data, string? Fill, string? Stroke = "#000000", double Width = 1);

    private const string Paper = "M3.5,1.5 H10.5 L13.5,4.5 V14.5 H3.5 Z";
    private const string Lines = "M5.5,6.5 H11.5 M5.5,8.5 H11.5 M5.5,10.5 H11.5 M5.5,12.5 H9.5";
    private const string Folder = "M1.5,4.5 H6 L7.5,3 H13.5 V13.5 H1.5 Z";
    private const string PlusBadge = "M10,10 H16 V12 H14 V16 H12 V12 H10 Z M12,10 V8 H14 V10 Z";

    private static readonly Dictionary<string, Layer[]> Defs = new()
    {
        ["new"] = [new(Paper, "#FFFFFF"), new(Lines, null, "#7F7F7F"), new("M11,9 L13,11 L11,13 L9,11 Z M11,8 V14 M8,11 H14", "#FFFF00", "#C08000")],
        ["newGroup"] = [new(Folder, "#FFE070", "#806000"), new("M10.5,8.5 H15.5 M13,6 V11", null, "#008000", 2)],
        ["copy"] = [new("M1.5,1.5 H8.5 V10.5 H1.5 Z", "#FFFFFF"), new("M6.5,5.5 H13.5 V14.5 H6.5 Z", "#FFFFFF"), new("M8,8.5 H12 M8,10.5 H12 M8,12.5 H11", null, "#7F7F7F")],
        ["edit"] = [new(Paper, "#FFFFFF"), new(Lines, null, "#7F7F7F"), new("M7,14 L8,11 L14,5 L16,7 L10,13 Z", "#FFD040", "#604000")],
        ["delete"] = [new(Paper, "#FFFFFF"), new("M5,5 L12,12 M12,5 L5,12", null, "#D00000", 2.2)],
        ["refresh"] = [new("M13,6 A5.5,5.5 0 1 0 13.5,10", null, "#008000", 2), new("M10,2 L15,6 L10,8 Z", "#008000", "#008000")],
        ["find"] = [new("M6.5,1.5 A5,5 0 1 1 6.49,1.5 Z", "#E0F0FF", "#000080"), new("M10,10 L15,15", null, "#000000", 2.4)],
        ["print"] = [new("M4.5,1.5 H11.5 V6.5 H4.5 Z", "#FFFFFF"), new("M1.5,6.5 H14.5 V11.5 H1.5 Z", "#C0C0C0"), new("M4.5,9.5 H11.5 V14.5 H4.5 Z", "#FFFFFF"), new("M12,8 H13", null, "#00A000", 1.5)],
        ["copyTable"] = [new("M1.5,2.5 H12.5 V13.5 H1.5 Z", "#FFFFFF"), new("M1.5,5.5 H12.5 M1.5,8.5 H12.5 M1.5,11 H12.5 M5.5,2.5 V13.5", null, "#008000"), new("M10,10 H16 V16 H10 Z", "#D0F0D0", "#006000")],
        ["post"] = [new(Paper, "#FFFFFF"), new(Lines, null, "#7F7F7F"), new("M5,9 L8,12 L14,4", null, "#008000", 2.4)],
        ["unpost"] = [new(Paper, "#FFFFFF"), new(Lines, null, "#7F7F7F"), new("M12,13 A4,4 0 1 0 8,13", null, "#C00000", 2), new("M5,11 L8,14 L10,11 Z", "#C00000", "#C00000")],
        ["storno"] = [new("M2,5 H12 L9,2 M12,5 L9,8", null, "#000080", 1.6), new("M14,11 H4 L7,8 M4,11 L7,14", null, "#C00000", 1.6)],
        ["fillDown"] = [new("M1.5,1.5 H14.5 V6.5 H1.5 Z", "#FFFFFF"), new("M8,7 V14 M5,11 L8,14 L11,11", null, "#000080", 1.8)],
        ["company"] = [new("M2.5,4.5 H9.5 V14.5 H2.5 Z", "#C0C0C0"), new("M9.5,7.5 H13.5 V14.5 H9.5 Z", "#A0A0A0"), new("M4,6.5 H5 M6.5,6.5 H8 M4,9 H5 M6.5,9 H8 M4,11.5 H5 M6.5,11.5 H8", null, "#000080", 1.2)],
        ["partners"] = [new("M5,1.5 A2.5,2.5 0 1 1 4.99,1.5 Z M1.5,10 A3.5,3 0 0 1 8.5,10 V11.5 H1.5 Z", "#4080FF", "#002080"), new("M11,4.5 A2.5,2.5 0 1 1 10.99,4.5 Z M7.5,13 A3.5,3 0 0 1 14.5,13 V14.5 H7.5 Z", "#40B040", "#005000")],
        ["chart"] = [new("M2.5,1.5 H13.5 V14.5 H2.5 Z", "#FFFFE0"), new("M4.5,4.5 H6 M7,4.5 H12 M4.5,7.5 H6 M7,7.5 H12 M4.5,10.5 H6 M7,10.5 H12", null, "#800000", 1.2)],
        ["operation"] = [new(Paper, "#FFFFFF"), new("M5,6.5 H8 M5,9.5 H8 M9.5,6.5 H12 M9.5,9.5 H12", null, "#000080"), new("M8.5,5 V12", null, "#7F7F7F")],
        ["journal"] = [new("M2.5,1.5 H12.5 V14.5 H2.5 Z", "#2050C0", "#001060"), new("M4.5,1.5 V14.5", null, "#FFFFFF"), new("M6.5,4.5 H11 V7.5 H6.5 Z", "#FFFFFF", "#FFFFFF")],
        ["bank"] = [new("M1.5,6 L8,1.5 L14.5,6 Z", "#C0C0C0"), new("M3.5,7 V12 M6.5,7 V12 M9.5,7 V12 M12.5,7 V12", null, "#000000", 1.6), new("M1.5,13.5 H14.5", null, "#000000", 1.6)],
        ["cashIn"] = [new("M1.5,4.5 H14.5 V11.5 H1.5 Z", "#B0E0A0", "#006000"), new("M8,5.5 A2.5,2.5 0 1 1 7.99,5.5 Z", null, "#006000"), new("M12,13 V16 M10.5,14.5 H13.5", null, "#008000", 1.6)],
        ["cashOut"] = [new("M1.5,4.5 H14.5 V11.5 H1.5 Z", "#B0E0A0", "#006000"), new("M8,5.5 A2.5,2.5 0 1 1 7.99,5.5 Z", null, "#006000"), new("M10.5,14.5 H13.5", null, "#C00000", 1.6)],
        ["receipt"] = [new("M2.5,5.5 L8,3 L13.5,5.5 V12.5 L8,15 L2.5,12.5 Z", "#E0B070", "#604020"), new("M2.5,5.5 L8,8 L13.5,5.5 M8,8 V15", null, "#604020")],
        ["invoice"] = [new(Paper, "#FFFFFF"), new(Lines, null, "#7F7F7F"), new("M5,3.5 H9", null, "#C00000", 1.5)],
        ["balance"] = [new("M8,2 V14 M4,14 H12 M2,5 H14", null, "#404040", 1.4), new("M0.5,10 L2.5,5 L4.5,10 Z M11.5,10 L13.5,5 L15.5,10 Z", "#FFD040", "#806000")],
        ["calendar"] = [new("M1.5,2.5 H14.5 V14.5 H1.5 Z", "#FFFFFF"), new("M1.5,2.5 H14.5 V5.5 H1.5 Z", "#C00000", "#800000"), new("M4,8 H6 M7,8 H9 M10,8 H12 M4,11 H6 M7,11 H9 M10,11 H12", null, "#404040", 1.4)],
        ["users"] = [new("M8,1.5 A3,3 0 1 1 7.99,1.5 Z", "#F0C090", "#804000"), new("M2.5,15 A5.5,5 0 0 1 13.5,15 Z", "#4060C0", "#002080")],
        ["audit"] = [new(Paper, "#FFFFF0"), new(Lines, null, "#7F7F7F"), new("M9.5,9.5 A3,3 0 1 1 9.49,9.5 Z", "#E0F0FF", "#000080"), new("M12,13 L15,16", null, "#000000", 2)],
        ["settings"] = [new("M8,4 A4,4 0 1 1 7.99,4 Z", "#C0C0C0", "#404040", 3), new("M8,6.5 A1.5,1.5 0 1 1 7.99,6.5 Z", "#FFFFFF")],
        ["lock"] = [new("M4.5,7.5 V5 A3.5,3.5 0 0 1 11.5,5 V7.5", null, "#404040", 1.6), new("M2.5,7.5 H13.5 V14.5 H2.5 Z", "#FFD040", "#806000")],
        ["unlock"] = [new("M4.5,7.5 V5 A3.5,3.5 0 0 1 11.5,5", null, "#404040", 1.6), new("M2.5,7.5 H13.5 V14.5 H2.5 Z", "#FFD040", "#806000")],
        ["report"] = [new(Paper, "#FFFFFF"), new("M5.5,13 V9 M8,13 V6 M10.5,13 V10", null, "#000080", 2)],
        ["doc"] = [new(Paper, "#FFFFFF"), new(Lines, null, "#7F7F7F")],
        ["import"] = [new("M1.5,9.5 H14.5 V14.5 H1.5 Z", "#C0C0C0"), new("M8,1 V9 M5,6 L8,9 L11,6", null, "#000080", 1.8)],
        ["catalog"] = [new(Folder, "#FFE070", "#806000"), new("M4,7.5 H11 M4,10 H11", null, "#806000")],
        ["balances"] = [new("M1.5,2.5 H14.5 V13.5 H1.5 Z", "#FFFFFF"), new("M1.5,5.5 H14.5 M6.5,2.5 V13.5", null, "#808080"), new("M8,11 L10,8 L12,10 L14,6", null, "#C00000", 1.4)],
        ["filter"] = [new("M1.5,2.5 H14.5 L9.5,8.5 V14 L6.5,12.5 V8.5 Z", "#80C0FF", "#002080")],
        ["filterOff"] = [new("M1.5,2.5 H14.5 L9.5,8.5 V14 L6.5,12.5 V8.5 Z", "#E0E0E0", "#606060"), new("M10,10 L15,15 M15,10 L10,15", null, "#C00000", 1.6)],
        ["help"] = [new("M8,1 A7,7 0 1 1 7.99,1 Z", "#FFFFFF", "#000080"), new("M5.5,6 A2.5,2.5 0 1 1 9,8.3 C8,8.8 8,9.5 8,10.5 M8,12 V13.5", null, "#000080", 1.6)],
        ["close"] = [new("M3,3 L13,13 M13,3 L3,13", null, "#000000", 1.8)],
        ["window"] = [new("M1.5,2.5 H14.5 V13.5 H1.5 Z", "#FFFFFF"), new("M1.5,2.5 H14.5 V5 H1.5 Z", "#0A246A", "#0A246A")],
        ["sortAsc"] = [new("M4,2 V14 M1.5,11.5 L4,14 L6.5,11.5", null, "#000000", 1.4), new("M9,3.5 H15 M9,7.5 H13 M9,11.5 H11", null, "#000080", 1.6)],
        ["element"] = [new("M3.5,4.5 H12.5 V11.5 H3.5 Z", "#FFFFFF", "#000080"), new("M5.5,8 H10.5", null, "#000080", 1.4)],
        ["export"] = [new("M1.5,9.5 H14.5 V14.5 H1.5 Z", "#C0C0C0"), new("M8,9 V1.5 M5,4.5 L8,1.5 L11,4.5", null, "#008000", 1.8)],
        ["columns"] = [new("M1.5,2.5 H14.5 V13.5 H1.5 Z", "#FFFFFF"), new("M1.5,5.5 H14.5", null, "#808080"), new("M6,2.5 V13.5 M10.5,2.5 V13.5", null, "#000080", 1.4)],
        ["levelUp"] = [new(Folder, "#FFE070", "#806000"), new("M8,12 V6 M5.5,8.5 L8,6 L10.5,8.5", null, "#008000", 1.6)],
    };

    /// <summary>Corespondența cu simbolurile folosite în textele vechi ale butoanelor.</summary>
    private static readonly Dictionary<string, string> Glyphs = new()
    {
        ["➕"] = "new", ["✎"] = "edit", ["✖"] = "delete", ["⟳"] = "refresh", ["🔍"] = "find", ["🖨"] = "print", ["📋"] = "copyTable",
        ["✔"] = "post", ["↺"] = "unpost", ["⇄"] = "storno", ["⇩"] = "fillDown", ["⬇"] = "import", ["⧉"] = "copy",
        ["🏢"] = "company", ["🤝"] = "partners", ["📒"] = "chart", ["✍"] = "operation", ["🗂"] = "journal", ["🏦"] = "bank",
        ["💵"] = "cashIn", ["💸"] = "cashOut", ["📦"] = "receipt", ["🧾"] = "invoice", ["⚖"] = "balance", ["📅"] = "calendar",
        ["👤"] = "users", ["📜"] = "audit", ["⚙"] = "settings", ["🔒"] = "lock", ["🔓"] = "unlock", ["📊"] = "report", ["📄"] = "doc",
    };

    public static bool Exists(string name) => Defs.ContainsKey(name);

    /// <summary>Desparte „🖨 Tipărește” în (pictograma „print”, „Tipărește”).</summary>
    public static (string? Icon, string Text) Split(string text)
    {
        var sp = text.IndexOf(' ');
        var head = sp < 0 ? text : text[..sp];
        return Glyphs.TryGetValue(head, out var icon) ? (icon, sp < 0 ? "" : text[(sp + 1)..]) : (null, text);
    }

    public static Control Get(string name, double size = 16)
    {
        var canvas = new Canvas { Width = 16, Height = 16 };
        foreach (var l in Defs.TryGetValue(name, out var d) ? d : Defs["doc"])
            canvas.Children.Add(new Avalonia.Controls.Shapes.Path
            {
                Data = Geometry.Parse(l.Data),
                Fill = l.Fill is null ? null : new SolidColorBrush(Color.Parse(l.Fill)),
                Stroke = l.Stroke is null ? null : new SolidColorBrush(Color.Parse(l.Stroke)),
                StrokeThickness = l.Width,
                StrokeJoin = PenLineJoin.Miter,
            });
        return size == 16 ? canvas : new Viewbox { Width = size, Height = size, Child = canvas };
    }
}
