using System.Text.RegularExpressions;
using CE.Platform.PdfImport;
using static CE.Infrastructure.PdfImport.PdfValues;

namespace CE.Infrastructure.PdfImport;

/// <summary>Identitatea firmei curente, folosită la clasificare (intrare / ieșire / altă firmă). Niciodată doar după denumire.</summary>
public sealed record CompanyIdentity(string Name, string? FiscalCode, IReadOnlyList<string> Ibans)
{
    public bool IsCompany(PartyInfo p) =>
        (FiscalCode is { Length: > 0 } && p.FiscalCode == FiscalCode) || (p.Iban is not null && Ibans.Contains(p.Iban));
}

/// <summary>Identifică tipul documentului și alege parserul potrivit.</summary>
public static class PdfRecognizer
{
    public static RecognitionResult Recognize(PdfTextDocument doc, CompanyIdentity company)
    {
        var r = new RecognitionResult { Pages = doc.Pages.Count, TextSource = doc.Source };
        if (doc.WordCount == 0)
        {
            r.Kind = PdfDocKinds.Unknown;
            r.KindReason = "Documentul nu conține text și nu a putut fi recunoscut prin OCR.";
            r.Warnings.Add(r.KindReason);
            return r;
        }
        var head = Norm(string.Join(" ", doc.Lines.Take(80).Select(l => l.Text)));
        var top = Norm(string.Join(" ", doc.Lines.Take(15).Select(l => l.Text)));
        var all = Norm(doc.FullText);

        if (Regex.IsMatch(top, @"АКТ СВЕРКИ|ACT(UL)? DE VERIFICARE|ACT DE CONCILIERE|ACT DE RECONCILIERE"))
        {
            r.Kind = PdfDocKinds.Unknown;
            r.Format = null;
            r.KindReason = "Act de verificare a decontărilor (акт сверки): nu este document primar, nu se înregistrează. Se poate folosi la verificarea soldurilor cu partenerul.";
            return r;
        }
        if (Regex.IsMatch(head, @"FACTURA FISCALA|НАЛОГОВАЯ НАКЛАДНАЯ") && Regex.IsMatch(all, @"\b10\.1\b") && all.Contains("CUMPARATOR/BENEFICIAR"))
            EFacturaParser.Parse(doc, r);
        else if (Regex.IsMatch(head, @"EXTRAS DE CONT NR\.") && head.Contains("TITULAR:"))
            MaibStatementParser.Parse(doc, r);
        else if (head.Contains("EXTRAS DE CONT") && head.Contains("NR. CONTULUI"))
            LegacyStatementParser.Parse(doc, r);
        else if (Regex.IsMatch(head, @"ORDIN DE PLATA|ПЛАТЕЖНОЕ ПОРУЧЕНИЕ") || (head.Contains("PLATITOR") && head.Contains("BENEFICIAR") && head.Contains("DESTINATIA")))
            PaymentOrderParser.Parse(doc, r);
        else if (Regex.IsMatch(head, @"СЧЕТ НА ОПЛАТУ|СЧЁТ НА ОПЛАТУ|CONT DE PLATA NR|FACTURA PROFORMA|PROFORMA|INVOICE PROFORMA"))
            GenericInvoiceParser.Parse(doc, r, proforma: true);
        else if (Regex.IsMatch(top, @"FACTURA|СЧЕТ-ФАКТУРА|СЧЕТ ФАКТУРА|НАКЛАДНАЯ|INVOICE|AVIZ DE INSOTIRE"))
            GenericInvoiceParser.Parse(doc, r, proforma: false);
        else
        {
            r.Kind = PdfDocKinds.Unknown;
            r.KindConfidence = 0;
            r.KindReason = "Nu este o factură, un extras bancar sau un ordin de plată (sau formatul nu este cunoscut).";
        }
        Classify(r, company, doc);
        return r;
    }

    public static string Norm(string s) => RemoveDiacritics(s.ToUpperInvariant());

    /// <summary>Intrare / ieșire / altă firmă: după codul fiscal (IDNO) sau IBAN-ul firmei, nu după denumire.</summary>
    private static void Classify(RecognitionResult r, CompanyIdentity c, PdfTextDocument doc)
    {
        var src = doc.Source == "text" ? 1.0 : 0.8;
        switch (r.Format)
        {
            case null: return;
            case var _ when r.Kind == PdfDocKinds.BankStatement:
                if (!c.IsCompany(r.Holder))
                {
                    r.Kind = PdfDocKinds.Foreign;
                    r.KindReason = $"Extrasul aparține titularului {r.Holder.Name} (IDNO {r.Holder.FiscalCode}, IBAN {r.Holder.Iban}), nu firmei curente.";
                }
                else r.KindReason = "Titularul contului este firma curentă (" + (r.Holder.FiscalCode == c.FiscalCode ? "IDNO" : "IBAN") + ").";
                r.KindConfidence = 0.98 * src;
                return;
            case var _ when r.Kind == PdfDocKinds.PaymentOrder:
                if (c.IsCompany(r.Holder)) { r.KindReason = "Plătitorul este firma curentă."; r.KindConfidence = 0.97 * src; }
                else if (c.IsCompany(r.Beneficiary))
                {
                    r.KindReason = "Ordin de plată primit (beneficiarul este firma curentă): încasarea se înregistrează din extrasul bancar.";
                    r.KindConfidence = 0.9 * src;
                }
                else
                {
                    r.Kind = PdfDocKinds.Foreign;
                    r.KindReason = "Nici plătitorul, nici beneficiarul nu este firma curentă.";
                    r.KindConfidence = 0.9 * src;
                }
                return;
        }
        // facturi și conturi de plată
        var buyer = c.IsCompany(r.Buyer);
        var supplier = c.IsCompany(r.Supplier);
        if (r.Kind == PdfDocKinds.Proforma)
        {
            if (!buyer && !supplier)
            {
                r.Kind = PdfDocKinds.Foreign;
                r.KindReason = "Firma curentă nu apare ca furnizor sau cumpărător (după IDNO / IBAN).";
            }
            else r.KindReason = "Cont de plată (nu este document fiscal): nu se înregistrează în contabilitate; servește la plată și la verificarea facturii.";
            r.KindConfidence = 0.9 * src;
            return;
        }
        if (buyer && !supplier)
        {
            r.Kind = PdfDocKinds.PurchaseInvoice;
            r.KindReason = "Cumpărătorul este firma curentă (IDNO " + r.Buyer.FiscalCode + ") → Приход (factură de intrare).";
            r.KindConfidence = 0.97 * src;
        }
        else if (supplier && !buyer)
        {
            r.Kind = PdfDocKinds.SalesInvoice;
            r.KindReason = "Furnizorul este firma curentă (IDNO " + r.Supplier.FiscalCode + ") → Расход (factură de ieșire).";
            r.KindConfidence = 0.97 * src;
        }
        else if (supplier && buyer)
        {
            r.Kind = PdfDocKinds.Unknown;
            r.KindReason = "Firma curentă apare atât ca furnizor, cât și ca cumpărător.";
            r.KindConfidence = 0.3;
        }
        else
        {
            r.Kind = PdfDocKinds.Foreign;
            r.KindReason = r.Buyer.FiscalCode is null && r.Supplier.FiscalCode is null
                ? "Codurile fiscale ale părților nu au fost găsite: firma nu poate fi identificată (nu se identifică după denumire)."
                : $"Firma curentă nu este parte a documentului (furnizor IDNO {r.Supplier.FiscalCode ?? "?"}, cumpărător IDNO {r.Buyer.FiscalCode ?? "?"}).";
            r.KindConfidence = r.Buyer.FiscalCode is null && r.Supplier.FiscalCode is null ? 0.3 : 0.9 * src;
        }
    }
}

/// <summary>Funcții comune pentru parseri.</summary>
internal static class P
{
    public static string N(string s) => PdfRecognizer.Norm(s);
    public static bool Has(PdfLine l, string what) => N(l.Text).Contains(N(what));

    public static void Party(RecognitionResult r, string prefix, string role, PartyInfo p, double conf, Func<PdfBox?, double> baseConf)
    {
        r.SetField(prefix + "_name", role + ": denumirea", p.Name, Math.Min(conf, baseConf(p.Box)), p.Box);
        var fc = r.SetField(prefix + "_fiscal_code", role + ": cod fiscal (IDNO)", p.FiscalCode, Math.Min(conf, baseConf(p.Box)), p.Box);
        if (p.FiscalCode is not null)
        {
            if (IdnoValid(p.FiscalCode)) { fc.Confidence = Math.Max(fc.Confidence, 0.97); fc.Status = FieldStatus.Verified; fc.Note = "Cifra de control IDNO corectă."; }
            else { fc.Confidence = Math.Min(fc.Confidence, 0.5); fc.Status = FieldStatus.Review; fc.Note = "Cifra de control IDNO nu corespunde: verificați codul."; }
        }
        if (p.VatCode is not null || prefix is "supplier" or "buyer") r.SetField(prefix + "_vat_code", role + ": cod TVA", p.VatCode, baseConf(p.Box), p.Box);
        if (p.Address is not null) r.SetField(prefix + "_address", role + ": adresa", p.Address, baseConf(p.Box) * 0.95, p.Box);
        var ib = r.SetField(prefix + "_iban", role + ": IBAN", p.Iban, baseConf(p.Box), p.Box);
        if (p.Iban is not null)
        {
            if (IbanValid(p.Iban)) { ib.Confidence = Math.Max(ib.Confidence, 0.97); ib.Status = FieldStatus.Verified; ib.Note = "Cifrele de control IBAN corecte."; }
            else { ib.Confidence = Math.Min(ib.Confidence, 0.4); ib.Status = FieldStatus.Mismatch; ib.Note = "Cifrele de control IBAN nu corespund."; }
        }
        if (p.BankName is not null) r.SetField(prefix + "_bank", role + ": banca", p.BankName, baseConf(p.Box) * 0.95, p.Box);
        if (p.BankCode is not null) r.SetField(prefix + "_bic", role + ": codul băncii (BIC)", p.BankCode, baseConf(p.Box), p.Box);
    }

    /// <summary>Împarte „Nume, adresă” (prima virgulă), cu tratarea localităților lipite de nume („G.T. X S.POHOARNA, ...”).</summary>
    public static (string? Name, string? Address) SplitNameAddress(string text)
    {
        var t = Regex.Replace(text, @"\s+", " ").Trim().TrimEnd(',');
        if (t.Length == 0) return (null, null);
        var comma = t.IndexOf(", ", StringComparison.Ordinal);
        var name = comma > 0 ? t[..comma] : t;
        var address = comma > 0 ? t[(comma + 2)..] : null;
        var loc = Regex.Match(name, @"\s((?:SEC|MUN|OR|S|COM|R-?NUL|STR|BD|SAT)\.(?![A-Z]\.)[A-ZĂÂÎȘȚŞŢ][A-Za-zĂÂÎȘȚŞŢăâîșțşţ]{2,}.*)$");
        if (loc.Success && loc.Index > 3)
        {
            address = loc.Groups[1].Value + (address is null ? "" : ", " + address);
            name = name[..loc.Index];
        }
        return (CleanName(name), address?.Trim().TrimEnd(','));
    }

    public static decimal? Amount(PdfWord? w) => w is null ? null : Number(w.Text);
}

// =============================================================================================== e-Factura

/// <summary>
/// Factura fiscală electronică e-Factura (formularul tipizat, anexa 1 la Ordinul MF nr.118/2017), ro/ru:
/// coloanele tabelului se identifică după etichetele „10.1”…„10.8”; totalurile din rândul „12. TOTAL”.
/// </summary>
internal static class EFacturaParser
{
    public static void Parse(PdfTextDocument doc, RecognitionResult r)
    {
        r.Format = "e-Factura (Ordinul MF nr.118/2017)";
        r.Kind = PdfDocKinds.PurchaseInvoice;   // provizoriu; se decide la clasificare
        var lines = doc.Lines.ToList();

        // număr și date
        var noWord = doc.Words.Where(w => w.Page == 1 && w.Y0 < 140).FirstOrDefault(w => InvoiceNoRx.IsMatch(w.Text));
        r.DocNumber = noWord is null ? null : InvoiceNoRx.Match(noWord.Text).Value;
        r.SetField("doc_number", "Seria și numărul", r.DocNumber, doc.BaseConfidence(noWord?.Box), noWord?.Box,
            note: noWord is null ? "Factura nu are serie și număr (ciornă e-Factura neînregistrată la SFS)." : null);
        var dl = lines.FirstOrDefault(l => l.Page == 1 && P.Has(l, "Data eliberarii"));
        if (dl is not null)
        {
            var dates = dl.Words.Where(w => DateRx.IsMatch(w.Text)).ToList();
            r.DocDate = dates.Count > 0 ? Date(dates[0].Text) : null;
            r.DeliveryDate = dates.Count > 1 ? Date(dates[1].Text) : r.DocDate;
            r.SetField("doc_date", "Data eliberării", Iso(r.DocDate), doc.BaseConfidence(dates.FirstOrDefault()?.Box), dates.FirstOrDefault()?.Box);
            r.SetField("delivery_date", "Data livrării", Iso(r.DeliveryDate), doc.BaseConfidence(dates.LastOrDefault()?.Box), dates.LastOrDefault()?.Box);
        }
        else r.SetField("doc_date", "Data eliberării", null, 0);

        // părțile
        var furn = lines.FirstOrDefault(l => l.Page == 1 && P.Has(l, "Furnizor:"));
        var cump = lines.FirstOrDefault(l => l.Page == 1 && P.Has(l, "Cumparator/beneficiar"));
        var deleg = lines.FirstOrDefault(l => l.Page == 1 && cump is not null && l.Y > cump.Y && Regex.IsMatch(l.Text, @"^3\.\s"));
        if (furn is not null) r.Supplier = Party(lines, furn, cump?.Y ?? furn.Y + 25);
        if (cump is not null) r.Buyer = Party(lines, cump, deleg?.Y ?? cump.Y + 22);
        P.Party(r, "supplier", "Furnizor", r.Supplier, 0.95, doc.BaseConfidence);
        P.Party(r, "buyer", "Cumpărător", r.Buyer, 0.95, doc.BaseConfidence);

        // locurile de încărcare / descărcare
        var places = lines.FirstOrDefault(l => l.Page == 1 && P.Has(l, "Punct incarcare"));
        if (places is not null)
        {
            var near = lines.Where(l => l.Page == 1 && Math.Abs(l.Y - places.Y) <= 9).ToList();
            var load = string.Join(" ", near.SelectMany(l => l.Words).Where(w => w.X0 >= 60 && w.X0 < 230 && !Regex.IsMatch(w.Text, "^(Punct|încărcare|incarcare|Пункт|погрузки)$")).OrderBy(w => w.Y0).ThenBy(w => w.X0).Select(w => w.Text));
            var unload = string.Join(" ", near.SelectMany(l => l.Words).Where(w => w.X0 >= 295 && w.X0 < 420).OrderBy(w => w.Y0).ThenBy(w => w.X0).Select(w => w.Text));
            if (load.Length > 0) r.SetField("loading_place", "Punct încărcare", load, 0.9);
            if (unload.Length > 0) r.SetField("unloading_place", "Punct descărcare", unload, 0.9);
        }

        // tabelul
        ParseTable(doc, r);
        r.Currency = "MDL";
        r.SetField("currency", "Valuta", "MDL", 0.9, note: "e-Factura: sumele sunt în lei (MDL).");
    }

    private static PartyInfo Party(List<PdfLine> lines, PdfLine label, double untilY)
    {
        var block = lines.Where(l => l.Page == label.Page && l.Y >= label.Y - 1.5 && l.Y < untilY - 1.5).ToList();
        var words = block.SelectMany(l => l.Words).Where(w => w.X0 >= 55 && w.X0 < 420 && !Regex.IsMatch(w.Text, @"^(Поставщик|Покупатель/получатель|Cumpărător/beneficiar:|Furnizor:)$"))
            .OrderBy(w => Math.Round(w.Yc / 3)).ThenBy(w => w.X0).ToList();
        var text = string.Join(" ", words.Select(w => w.Text));
        var p = new PartyInfo { Box = PdfLine.Union(words) };
        var contIdx = Regex.Match(text, @"\bCont\b");
        var head = contIdx.Success ? text[..contIdx.Index] : text;
        var tail = contIdx.Success ? text[(contIdx.Index + 4)..] : "";
        (p.Name, p.Address) = P.SplitNameAddress(head);
        p.Iban = Iban(tail) ?? Iban(text);
        if (tail.Length > 0)
        {
            var parts = tail.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList();
            if (parts.Count > 0 && Iban(parts[0]) is not null) parts.RemoveAt(0);
            var bic = parts.LastOrDefault(x => BicRx.IsMatch(x.Replace(" ", "")));
            if (bic is not null) { p.BankCode = BicRx.Match(bic.Replace(" ", "")).Value; parts.Remove(bic); }
            var bank = string.Join(", ", parts).Replace("' ", "'").Replace(" '", "'").Trim();
            p.BankName = bank.Length == 0 ? null : Regex.Replace(bank, @"\s+", " ");
        }
        // c.f. / nr.TVA pe rândul etichetei (±4 puncte), codul TVA pe rândul „ф.к./ код НДС” de dedesubt
        var cfLine = lines.Where(l => l.Page == label.Page && Math.Abs(l.Y - label.Y) <= 4 && l.Words.Any(w => w.Text.StartsWith("c.f.")))
            .OrderBy(l => Math.Abs(l.Y - label.Y)).FirstOrDefault();
        var fc = cfLine?.Words.FirstOrDefault(w => w.X0 >= 455 && Regex.IsMatch(w.Text, @"^\d{13}$"));
        p.FiscalCode = fc?.Text;
        var vatLine = lines.Where(l => l.Page == label.Page && l.Y > label.Y && l.Y < label.Y + 12 && l.Words.Any(w => w.Text == "НДС")).FirstOrDefault();
        var vat = vatLine?.Words.FirstOrDefault(w => w.X0 >= 455 && Regex.IsMatch(w.Text, @"^\d{5,13}$"));
        p.VatCode = vat?.Text;
        if (fc is not null) p.Box = p.Box is null ? fc.Box : p.Box.Union(fc.Box);
        return p;
    }

    private sealed record Col(string Key, double X);

    private static void ParseTable(PdfTextDocument doc, RecognitionResult r)
    {
        foreach (var page in doc.Pages)
        {
            var header = page.Lines.FirstOrDefault(l => l.Words.Count(w => Regex.IsMatch(w.Text, @"^10\.\d{1,2}$")) >= 6);
            var totalLine = page.Lines.FirstOrDefault(l => Regex.IsMatch(l.Text, @"^12\.\s*TOTAL"));
            if (header is null) continue;
            var cols = header.Words.Where(w => Regex.IsMatch(w.Text, @"^10\.\d{1,2}$")).Select(w => new Col(w.Text, w.Xc)).OrderBy(c => c.X).ToList();
            string? ColOf(PdfWord w)
            {
                Col? best = null;
                foreach (var c in cols) if (best is null || Math.Abs(c.X - w.Xc) < Math.Abs(best.X - w.Xc)) best = c;
                return best?.Key;
            }
            // coloana denumirii se termină înaintea etichetei „10.2” (unitatea de măsură)
            var unitLabel = header.Words.FirstOrDefault(w => w.Text == "10.2");
            var nameLimit = unitLabel is not null ? unitLabel.X0 - 6 : 160;
            var rows = page.Lines.Where(l => l.Y > header.Y + 5 && (totalLine is null || l.Y < totalLine.Y - 1)).ToList();
            ExtractedLine? cur = null;
            foreach (var l in rows)
            {
                var nums = l.Words.Where(w => w.X0 >= nameLimit).ToList();
                var amountWord = nums.FirstOrDefault(w => ColOf(w) == "10.5" && Number(w.Text) is not null);
                var totalWord = nums.FirstOrDefault(w => ColOf(w) == "10.8" && Number(w.Text) is not null);
                if (amountWord is not null && totalWord is not null)
                {
                    var name = string.Join(" ", l.Words.Where(w => w.X0 < nameLimit).Select(w => w.Text));
                    var qty = nums.FirstOrDefault(w => ColOf(w) == "10.3");
                    var price = nums.FirstOrDefault(w => ColOf(w) == "10.4");
                    var rate = nums.FirstOrDefault(w => ColOf(w) == "10.6");
                    var vat = nums.FirstOrDefault(w => ColOf(w) == "10.7");
                    var unit = nums.FirstOrDefault(w => ColOf(w) == "10.2");
                    cur = new ExtractedLine
                    {
                        Name = name, Unit = unit?.Text, Quantity = P.Amount(qty) ?? 0, Price = P.Amount(price) ?? 0, Amount = P.Amount(amountWord) ?? 0,
                        VatRate = rate is null || rate.Text.Trim() is "-" or "—" ? null : Number(rate.Text), VatAmount = P.Amount(vat) ?? 0,
                        Total = P.Amount(totalWord) ?? 0, Box = l.Box, Confidence = doc.BaseConfidence(l.Box),
                    };
                    var code = Regex.Match(name, @"^([A-Z0-9][A-Z0-9\-]{3,})\.?\s");
                    if (code.Success) cur.Code = code.Groups[1].Value;
                    r.Lines.Add(cur);
                }
                else if (cur is not null && l.Words.All(w => w.X0 < nameLimit))
                {
                    var add = l.Text;
                    cur.Name = cur.Name.EndsWith('-') ? cur.Name + add : cur.Name + " " + add;
                    cur.Box = cur.Box?.Union(l.Box) ?? l.Box;
                }
            }
            if (totalLine is not null)
            {
                var net = totalLine.Words.FirstOrDefault(w => ColOf(w) == "10.5" && Number(w.Text) is not null);
                var vat = totalLine.Words.FirstOrDefault(w => ColOf(w) == "10.7" && Number(w.Text) is not null);
                var tot = totalLine.Words.FirstOrDefault(w => ColOf(w) == "10.8" && Number(w.Text) is not null);
                r.NetTotal = P.Amount(net);
                r.VatTotal = P.Amount(vat) ?? 0;
                r.Total = P.Amount(tot);
                r.SetField("net_total", "Total fără TVA", Money(r.NetTotal), doc.BaseConfidence(net?.Box), net?.Box);
                r.SetField("vat_total", "Total TVA", Money(r.VatTotal), doc.BaseConfidence(vat?.Box ?? totalLine.Box), vat?.Box);
                r.SetField("total", "Total cu TVA", Money(r.Total), doc.BaseConfidence(tot?.Box), tot?.Box);
            }
        }
        foreach (var l in r.Lines) l.Name = Regex.Replace(l.Name, @"\s+", " ").Trim();
    }
}

// =============================================================================================== extras MAIB (format nou)

/// <summary>Extrasul de cont MAIB (format „CURRENT_ACCOUNT_STATEMENT”): antet cu titular/IDNO/IBAN/solduri; tranzacții ancorate în coloana N/O + data.</summary>
internal static class MaibStatementParser
{
    public static void Parse(PdfTextDocument doc, RecognitionResult r)
    {
        r.Format = "Extras de cont MAIB";
        r.Kind = PdfDocKinds.BankStatement;
        var lines = doc.Lines.ToList();
        PdfLine? L(string label) => lines.FirstOrDefault(l => P.Has(l, label));
        string? After(PdfLine? l, string label, double maxX = 370)
        {
            if (l is null) return null;
            var idx = l.Words.FindIndex(w => P.N(w.Text).StartsWith(P.N(label), StringComparison.Ordinal));
            return idx < 0 ? null : string.Join(" ", l.Words.Skip(idx + 1).Where(w => w.X0 < maxX).Select(w => w.Text));
        }
        decimal? Right(PdfLine? l) => l is null ? null : l.Words.Where(w => w.X0 > 450).Select(w => Number(w.Text)).FirstOrDefault(n => n is not null);

        var titular = L("Titular:");
        r.Holder = new PartyInfo
        {
            Name = CleanName(After(titular, "Titular:")),
            FiscalCode = After(L("IDNO:"), "IDNO:")?.Trim(),
            Iban = Iban(After(L("IBAN:"), "IBAN:")),
            BankName = lines.Take(3).Select(l => l.Text).FirstOrDefault(t => t.StartsWith("BC")) is { } b ? b.Replace("вЂќ", "\"").Replace("”", "\"") : "BC \"MAIB\" SA",
            BankCode = doc.Words.Where(w => w.Page == 1 && w.Y0 < 90).Select(w => w.Text).FirstOrDefault(t => BicRx.IsMatch(t)),
            Box = titular?.Box,
        };
        var bankFiscal = doc.Words.Where(w => w.Page == 1 && w.Y0 < 90).Select(w => w.Text).FirstOrDefault(t => Regex.IsMatch(t, @"^\d{13}$"));
        r.Supplier = new PartyInfo { Name = "BC \"MAIB\" SA", FiscalCode = bankFiscal, BankCode = r.Holder.BankCode };
        P.Party(r, "holder", "Titular", r.Holder, 0.97, doc.BaseConfidence);
        var cur = After(L("Valuta:"), "Valuta:")?.Trim();
        r.Currency = cur is { Length: 3 } ? cur : "MDL";
        r.SetField("currency", "Valuta", r.Currency, 0.95, L("Valuta:")?.Box);

        r.OpeningBalance = Right(L("Sold Initial:"));
        r.TotalCredit = Right(L("Total Intrari:"));
        r.TotalDebit = Right(L("Total Iesiri:"));
        r.ClosingBalance = Right(L("Sold Final:"));
        r.SetField("opening_balance", "Sold inițial", Money(r.OpeningBalance), doc.BaseConfidence(L("Sold Initial:")?.Box), L("Sold Initial:")?.Box);
        r.SetField("total_credit", "Total intrări", Money(r.TotalCredit), doc.BaseConfidence(L("Total Intrari:")?.Box), L("Total Intrari:")?.Box);
        r.SetField("total_debit", "Total ieșiri", Money(r.TotalDebit), doc.BaseConfidence(L("Total Iesiri:")?.Box), L("Total Iesiri:")?.Box);
        r.SetField("closing_balance", "Sold final", Money(r.ClosingBalance), doc.BaseConfidence(L("Sold Final:")?.Box), L("Sold Final:")?.Box);

        var title = L("Extras de Cont nr.");
        var period = lines.FirstOrDefault(l => P.Has(l, "pentru perioada"));
        r.DocDate = title is null ? null : Dates(title.Text).Cast<DateOnly?>().LastOrDefault();
        var pd = period is null ? [] : Dates(period.Text).ToList();
        r.PeriodFrom = pd.Count > 0 ? pd[0] : null;
        r.PeriodTo = pd.Count > 1 ? pd[1] : r.PeriodFrom;
        r.DocNumber = null;
        r.SetField("doc_date", "Data extrasului", Iso(r.DocDate), doc.BaseConfidence(title?.Box), title?.Box);
        r.SetField("period", "Perioada", r.PeriodFrom is null ? null : $"{Iso(r.PeriodFrom)} – {Iso(r.PeriodTo)}", doc.BaseConfidence(period?.Box), period?.Box);

        // coloanele (din antetul tabelului de pe fiecare pagină: „Debit”, „Credit”)
        foreach (var page in doc.Pages)
        {
            var hdr = page.Lines.FirstOrDefault(l => l.Words.Any(w => w.Text == "Debit") && l.Words.Any(w => w.Text == "Credit"));
            var debitX = hdr?.Words.First(w => w.Text == "Debit").Xc ?? 487;
            var creditX = hdr?.Words.First(w => w.Text == "Credit").Xc ?? 547;
            var anchors = page.Lines
                .Select(l => (Line: l, No: l.Words.FirstOrDefault(w => w.X0 < 45 && Regex.IsMatch(w.Text, @"^\d{1,5}$")),
                              Date: l.Words.FirstOrDefault(w => w.X0 is >= 45 and < 100 && DateRx.IsMatch(w.Text))))
                .Where(a => a.No is not null && a.Date is not null && (hdr is null || a.Line.Y > hdr.Y))
                .ToList();
            var separators = page.Lines.Where(l => P.Has(l, "RULAJ ZI") || P.Has(l, "SOLD FINAL ZI") || P.Has(l, "SOLD INITIAL")).Select(l => l.Y).ToList();
            var body = page.Lines.Where(l => hdr is null || l.Y > hdr.Y + 6).Where(l => !separators.Contains(l.Y)).ToList();
            // linii izolate cu data zilei (sub „RULAJ ZI”) nu aparțin tranzacțiilor
            body = body.Where(l => !(l.Words.Count == 1 && DateRx.IsMatch(l.Words[0].Text) && l.Words[0].X0 is > 70 and < 100)).ToList();
            for (var i = 0; i < anchors.Count; i++)
            {
                var a = anchors[i];
                var y = a.Line.Y;
                var prevY = i > 0 ? anchors[i - 1].Line.Y : (hdr?.Y ?? 0);
                var nextY = i + 1 < anchors.Count ? anchors[i + 1].Line.Y : page.Height;
                // limitele benzii: separatorii „RULAJ ZI” dintre ancore
                var lo = Math.Max(prevY, separators.Where(s => s < y).DefaultIfEmpty(0).Max());
                var hi = Math.Min(nextY, separators.Where(s => s > y).DefaultIfEmpty(page.Height).Min());
                bool Closest(PdfLine l) =>
                    l.Y > lo && l.Y < hi &&
                    anchors.Where(o => o.Line.Y > lo - 0.1 && o.Line.Y < hi + 0.1).MinBy(o => Math.Abs(o.Line.Y - l.Y)).Line == a.Line;
                var band = body.Where(Closest).ToList();
                var tx = new BankTransaction { No = int.Parse(a.No!.Text), Date = Date(a.Date!.Text) ?? default };
                // documentul: coloana „No doc.” (x≈110-135), poate fi rupt pe două rânduri
                tx.DocNumber = string.Concat(band.SelectMany(l => l.Words).Where(w => w.X0 is >= 105 and < 138 && Regex.IsMatch(w.Text, @"^[A-Za-z0-9/\-]+$"))
                    .OrderBy(w => w.Y0).Select(w => w.Text));
                if (tx.DocNumber.Length == 0) tx.DocNumber = null;
                // partenerul: codul fiscal pe rândul ancorei; numele „(R) …” deasupra; contul dedesubt
                var partner = body.Where(l => l.Y > lo && l.Y < hi).SelectMany(l => l.Words).Where(w => w.X0 is >= 138 and < 298).ToList();
                var fcw = partner.Where(w => Regex.IsMatch(w.Text, @"^\d{13}$")).MinBy(w => Math.Abs(w.Yc - a.Line.Y));
                tx.CounterpartyFiscalCode = fcw is not null && Math.Abs(fcw.Yc - a.Line.Y) < 6 ? fcw.Text : null;
                var nameLine = partner.Where(w => w.Yc < a.Line.Y - 3 && w.Yc > a.Line.Y - 20).GroupBy(w => Math.Round(w.Yc)).OrderByDescending(g => g.Key).FirstOrDefault(g => g.Any(w => w.Text.StartsWith("(R)")));
                tx.CounterpartyName = nameLine is null ? null : CleanName(string.Join(" ", nameLine.OrderBy(w => w.X0).Select(w => w.Text)));
                var below = partner.Where(w => w.Yc > a.Line.Y + 3 && w.Yc < a.Line.Y + 18).OrderBy(w => w.Yc).ToList();
                tx.CounterpartyIban = below.Select(w => Iban(w.Text)).FirstOrDefault(x => x is not null);
                // detaliile plății: coloana de la x≈298 până la Debit
                var det = band.SelectMany(l => l.Words).Where(w => w.X0 >= 298 && w.X1 < debitX - 25).OrderBy(w => Math.Round(w.Yc)).ThenBy(w => w.X0).ToList();
                tx.Purpose = RejoinChunks(JoinWrapped(det));
                // sumele pe rândul ancorei
                var dw = a.Line.Words.Where(w => Math.Abs(w.Xc - debitX) < 30 && Number(w.Text) is not null).FirstOrDefault();
                var cw = a.Line.Words.Where(w => Math.Abs(w.Xc - creditX) < 30 && Number(w.Text) is not null).FirstOrDefault();
                var dv = P.Amount(dw) ?? 0;
                var cv = P.Amount(cw) ?? 0;
                tx.Direction = cv > 0 ? 1 : -1;
                tx.Amount = cv > 0 ? cv : dv;
                if (cv > 0 && dv > 0) tx.Note = "Rândul are atât debit, cât și credit.";
                tx.Box = PdfLine.Union(band.SelectMany(l => l.Words).Concat(partner.Where(w => w.Yc > lo && w.Yc < hi)));
                tx.Confidence = doc.BaseConfidence(a.Line.Box);
                Categorize(tx, bankFiscal);
                r.Transactions.Add(tx);
            }
        }
        r.Total = r.Transactions.Sum(t => t.Amount);
    }

    /// <summary>Unește cuvintele unui text rupt pe mai multe rânduri în coloane înguste („Factu ra/Cont”).</summary>
    public static string? JoinWrapped(List<PdfWord> words)
    {
        if (words.Count == 0) return null;
        var rows = new List<List<PdfWord>>();
        foreach (var w in words.OrderBy(w => w.Yc))
        {
            var last = rows.LastOrDefault();
            if (last is not null && Math.Abs(last.Average(x => x.Yc) - w.Yc) < 2.5) last.Add(w); else rows.Add([w]);
        }
        var s = string.Join(" ", rows.Select(g => string.Join(" ", g.OrderBy(w => w.X0).Select(w => w.Text))));
        return Regex.Replace(s, @"\s+", " ").Trim();
    }

    /// <summary>Comisioane bancare, plăți la buget (Trezoreria de Stat) sau plăți către parteneri.</summary>
    public static void Categorize(BankTransaction tx, string? bankFiscal)
    {
        var p = PdfRecognizer.Norm(tx.Purpose ?? "");
        var n = PdfRecognizer.Norm(tx.CounterpartyName ?? "");
        // comisioanele și plățile la buget sunt ieșiri; o intrare de la bancă (ex. decontarea plăților cu cardul) rămâne „other”
        if (tx.Direction < 0 && ((bankFiscal is not null && tx.CounterpartyFiscalCode == bankFiscal) || Regex.IsMatch(p, @"^COM\.|^COMIS|\bCOMISION")))
            tx.Category = "commission";
        else if (tx.Direction < 0 && (n.Contains("TREZORERIA") || (tx.CounterpartyIban?.Contains("TRG") ?? false) || p.StartsWith("/P/")))
            tx.Category = "treasury";
        else if (bankFiscal is not null && tx.CounterpartyFiscalCode == bankFiscal)
            tx.Category = "other";
        else tx.Category = tx.CounterpartyFiscalCode is null && tx.CounterpartyIban is null ? "other" : "partner";
    }
}

// =============================================================================================== extras MAIB (format vechi)

/// <summary>Extrasul de cont MAIB în formatul vechi (pagini orizontale, un rând pe tranzacție, data „dd.MM”).</summary>
internal static class LegacyStatementParser
{
    public static void Parse(PdfTextDocument doc, RecognitionResult r)
    {
        r.Format = "Extras de cont MAIB (format vechi)";
        r.Kind = PdfDocKinds.BankStatement;
        var lines = doc.Lines.ToList();
        string? After(string label)
        {
            var l = lines.FirstOrDefault(x => P.Has(x, label));
            if (l is null) return null;
            var t = l.Text;
            var i = P.N(t).IndexOf(P.N(label), StringComparison.Ordinal);
            return i < 0 ? null : t[(i + label.Length)..].Trim();
        }
        var titleLine = lines.FirstOrDefault(l => P.Has(l, "EXTRAS DE CONT"));
        var period = lines.FirstOrDefault(l => P.Has(l, "pentru") && Dates(l.Text).Count() >= 2)
                     ?? lines.FirstOrDefault(l => titleLine is not null && l.Page == titleLine.Page && l.Y > titleLine.Y && l.Y < titleLine.Y + 30 && Dates(l.Text).Count() >= 2);
        var pd = period is null ? [] : Dates(period.Text).ToList();
        r.PeriodFrom = pd.Count > 0 ? pd[0] : null;
        r.PeriodTo = pd.Count > 1 ? pd[1] : r.PeriodFrom;
        r.DocDate = r.PeriodTo;
        var bankLine = lines.FirstOrDefault(l => P.Has(l, "Cod bancar"));
        r.Holder = new PartyInfo
        {
            Name = CleanName(After("Titular:")),
            FiscalCode = After("Cod Fiscal:")?.Split(' ')[0],
            BankName = "BC \"MAIB\" SA",
            BankCode = bankLine?.Words.Select(w => w.Text).FirstOrDefault(t => BicRx.IsMatch(t)),
            Box = lines.FirstOrDefault(l => P.Has(l, "Titular:"))?.Box,
        };
        var account = After("Nr. contului:")?.Split(' ')[0];
        r.SetField("account_number", "Numărul contului (format vechi)", account, 0.95);
        // IBAN-ul MAIB = MD + cifre de control + AG + numărul contului completat la 18 cifre (verificat prin mod 97)
        if (account is not null && Regex.IsMatch(account, @"^\d{6,18}$") && (r.Holder.BankCode?.StartsWith("AGRNMD") ?? true))
            r.Holder.Iban = IbanFor("AG", account.PadLeft(18, '0'));
        P.Party(r, "holder", "Titular", r.Holder, 0.97, doc.BaseConfidence);
        if (r.Holder.Iban is not null && r.Field("holder_iban") is { } hi) { hi.Source = "calc"; hi.Note = "Calculat din numărul de cont " + account + " (format vechi MAIB); cifrele de control verificate."; }
        var cur = After("Valuta:")?.Split(' ')[0];
        r.Currency = cur is { Length: 3 } ? cur : "MDL";
        r.SetField("currency", "Valuta", r.Currency, 0.95);
        r.SetField("doc_date", "Data extrasului (sfârșitul perioadei)", Iso(r.DocDate), 0.9, period?.Box);
        r.SetField("period", "Perioada", r.PeriodFrom is null ? null : $"{Iso(r.PeriodFrom)} – {Iso(r.PeriodTo)}", 0.95, period?.Box);

        decimal? LastAmount(PdfLine? l) => l?.Words.Select(w => Number(w.Text)).LastOrDefault(n => n is not null);
        var opening = lines.FirstOrDefault(l => P.Has(l, "Sold initial"));
        var closing = lines.LastOrDefault(l => P.Has(l, "Sold final"));
        r.OpeningBalance = LastAmount(opening);
        r.ClosingBalance = LastAmount(closing);
        r.SetField("opening_balance", "Sold inițial", Money(r.OpeningBalance), doc.BaseConfidence(opening?.Box), opening?.Box);
        r.SetField("closing_balance", "Sold final", Money(r.ClosingBalance), doc.BaseConfidence(closing?.Box), closing?.Box);
        var totals = lines.LastOrDefault(l => P.Has(l, "Total Rulaje"));

        PdfLine? lastHdr = null;
        foreach (var page in doc.Pages)
        {
            // antetul tabelului apare doar pe prima pagină; paginile următoare folosesc aceleași coloane
            var own = page.Lines.FirstOrDefault(l => l.Words.Any(w => w.Text == "Debit") && l.Words.Any(w => w.Text == "Credit"));
            var hdr = own ?? lastHdr;
            if (hdr is null) continue;
            lastHdr = hdr;
            var debitX = hdr.Words.First(w => w.Text == "Debit").Xc;
            var creditX = hdr.Words.First(w => w.Text == "Credit").Xc;
            var destX = hdr.Words.FirstOrDefault(w => w.Text.StartsWith("Destina"))?.X0 - 50 ?? creditX + 30;
            var contX = hdr.Words.FirstOrDefault(w => w.Text == "Cont")?.X0 ?? 156;
            var fcX = hdr.Words.Where(w => w.Text == "Cod").Skip(0).FirstOrDefault(w => w.X0 > contX)?.X0 ?? 281;
            var nameX = hdr.Words.FirstOrDefault(w => w.Text == "Denumire")?.X0 ?? 343;
            var docX = hdr.Words.FirstOrDefault(w => w.Text == "Numarul")?.X0 ?? 448;
            var typeX = hdr.Words.FirstOrDefault(w => w.Text == "Tip")?.X0 ?? 505;
            var rows = page.Lines.Where(l => own is null || l.Y > own.Y + 12).ToList();
            var anchors = rows.Where(l => l.Words.Count > 3 && Regex.IsMatch(l.Words[0].Text, @"^\d{1,5}$") && l.Words[0].X0 < 45 &&
                                          Regex.IsMatch(l.Words[1].Text, @"^\d{2}\.\d{2}$")).ToList();
            for (var i = 0; i < anchors.Count; i++)
            {
                var a = anchors[i];
                var nextY = i + 1 < anchors.Count ? anchors[i + 1].Y : rows.Where(l => l.Y > a.Y && (P.Has(l, "Rulaje") || P.Has(l, "Sold final"))).Select(l => l.Y).DefaultIfEmpty(page.Height).Min();
                var band = rows.Where(l => l.Y >= a.Y - 1 && l.Y < nextY - 1).ToList();
                var ddmm = a.Words[1].Text.Split('.');
                var year = r.PeriodFrom?.Year ?? DateTime.Today.Year;
                var date = new DateOnly(year, int.Parse(ddmm[1]), int.Parse(ddmm[0]));
                if (r.PeriodFrom is { } pf && r.PeriodTo is { } pt && pf.Year != pt.Year && date < pf) date = date.AddYears(1);
                var tx = new BankTransaction { No = int.Parse(a.Words[0].Text), Date = date };
                string Col(double x0, double x1) => MaibStatementParser.JoinWrapped(band.SelectMany(l => l.Words).Where(w => w.X0 >= x0 - 2 && w.X0 < x1 - 2).ToList()) ?? "";
                tx.CounterpartyBankCode = a.Words.FirstOrDefault(w => w.X0 is > 80 and < 150)?.Text;
                tx.CounterpartyIban = Iban(Col(contX, fcX));
                var fc = Col(fcX, nameX).Trim();
                tx.CounterpartyFiscalCode = Regex.IsMatch(fc, @"^\d{13}$") ? fc : null;
                tx.CounterpartyName = CleanName(Col(nameX, docX));
                tx.DocNumber = Col(docX, typeX).Trim();
                var amountWord = a.Words.FirstOrDefault(w => w.X0 > typeX + 15 && w.X1 < destX + 40 && Number(w.Text) is not null && w.Text.Contains('.'));
                tx.Amount = P.Amount(amountWord) ?? 0;
                tx.Direction = amountWord is not null && Math.Abs(amountWord.Xc - creditX) < Math.Abs(amountWord.Xc - debitX) ? 1 : -1;
                tx.Purpose = MaibStatementParser.JoinWrapped(band.SelectMany(l => l.Words).Where(w => w.X0 >= destX).ToList());
                tx.Box = PdfLine.Union(band.SelectMany(l => l.Words));
                tx.Confidence = doc.BaseConfidence(a.Box);
                MaibStatementParser.Categorize(tx, "1002600003778");
                r.Transactions.Add(tx);
            }
        }
        r.TotalDebit = r.Transactions.Where(t => t.Direction < 0).Sum(t => t.Amount);
        r.TotalCredit = r.Transactions.Where(t => t.Direction > 0).Sum(t => t.Amount);
        if (totals is not null)
        {
            var nums = totals.Words.Select(w => Number(w.Text)).Where(n => n is not null).ToList();
            if (nums.Count >= 2) { r.SetField("total_debit", "Total rulaj debit", Money(nums[^2]), 0.95, totals.Box); r.SetField("total_credit", "Total rulaj credit", Money(nums[^1]), 0.95, totals.Box); }
        }
        r.Supplier = new PartyInfo { Name = "BC \"MAIB\" SA", FiscalCode = "1002600003778", BankCode = r.Holder.BankCode };
        r.Total = r.Transactions.Sum(t => t.Amount);
    }
}

// =============================================================================================== ordin de plată

internal static class PaymentOrderParser
{
    public static void Parse(PdfTextDocument doc, RecognitionResult r)
    {
        r.Format = "Ordin de plată";
        r.Kind = PdfDocKinds.PaymentOrder;
        var lines = doc.Lines.Where(l => l.Page == 1).ToList();
        PdfLine? L(string label, double after = -1) => lines.FirstOrDefault(l => l.Y > after && P.Has(l, label));
        var title = L("ORDIN DE PLATA") ?? L("ПЛАТЕЖНОЕ ПОРУЧЕНИЕ");
        if (title is not null)
        {
            var m = Regex.Match(title.Text, @"(?:Nr\.?|№)\s*([A-Za-z0-9\-/]+)");
            if (!m.Success) m = Regex.Match(title.Text, @"PL[AĂ]T[AĂ]\s+(\d{1,10})\b", RegexOptions.IgnoreCase);
            r.DocNumber = m.Success ? m.Groups[1].Value : null;
            var dateText = title.Text;
            var di = P.N(dateText).IndexOf("EMITERII", StringComparison.Ordinal);
            r.DocDate = Date(di >= 0 ? dateText[(di + 8)..] : dateText);
            r.SetField("doc_number", "Numărul ordinului", r.DocNumber, doc.BaseConfidence(title.Box), title.Box);
            r.SetField("doc_date", "Data emiterii", Iso(r.DocDate), doc.BaseConfidence(title.Box), title.Box);
        }
        var platiti = L("PLATITI");
        if (platiti is not null)
        {
            var aw = lines.Where(l => Math.Abs(l.Y - platiti.Y) < 8).SelectMany(l => l.Words)
                .Where(w => w.X0 < 230 && Number(w.Text) is not null && w.Text.Any(char.IsDigit) && Regex.IsMatch(w.Text, @"[.,\-]\d{2}$")).FirstOrDefault();
            r.Total = P.Amount(aw);
            r.SetField("total", "Suma", Money(r.Total), doc.BaseConfidence(aw?.Box), aw?.Box);
            var words = platiti.Words.Where(w => w.X0 > 290).Select(w => w.Text);
            r.SetField("amount_words", "Suma în litere", string.Join(" ", words), 0.9, platiti.Box);
        }
        // Blocurile se delimitează după etichete; la ordinele cu fonturi necodificate (etichete ilizibile) — după poziția
        // perechilor IBAN / cod fiscal: primul bloc este plătitorul, al doilea beneficiarul.
        var benef = lines.FirstOrDefault(l => l.Words.Count > 0 && P.N(l.Words[0].Text).StartsWith("BENEFICIAR"));
        var ibanLines = lines.Where(l => l.Words.Any(w => Iban(w.Text) is not null)).ToList();
        var payer = L("PLATITOR:") ?? ibanLines.FirstOrDefault(l => benef is null || l.Y < benef.Y - 3);
        var payerBank = L("PRESTATORUL PLATITOR");
        var benefBank = L("PRESTATORUL BENEFICIAR");
        var benefStart = benef is null ? ibanLines.Skip(1).FirstOrDefault() : ibanLines.Where(l => Math.Abs(l.Y - benef.Y) < 20).Select(l => (double?)l.Y).Min() is { } iy && iy < benef.Y ? lines.First(l => l.Y == iy) : benef;
        var dest = L("DESTINATIA PLATII") ?? L("TIPUL TRANSFERULUI");
        var code = L("CODUL TRANZACTIEI") ?? L("DATA PRIMIRII");
        r.Holder = Party(lines, payer, Math.Min(payerBank?.Y ?? double.MaxValue, benefStart?.Y ?? double.MaxValue));
        r.Beneficiary = Party(lines, benefStart, benefBank?.Y ?? dest?.Y ?? (benefStart?.Y ?? 0) + 60);
        // banca plătitorului: textul din dreapta etichetei (sau un rând „BC …” între plătitor și beneficiar)
        var pbLine = payerBank ?? lines.FirstOrDefault(l => payer is not null && benefStart is not null && l.Y > payer.Y && l.Y < benefStart.Y &&
                                                            l.Words.Any(w => w.X0 > 270 && Regex.IsMatch(w.Text, @"^(BC|B\.C\.)")));
        if (pbLine is not null) r.Holder.BankName = Bank(pbLine.Words.Where(w => w.X0 > 270));
        if (benefBank is not null)
        {
            var ws = benefBank.Words.Where(w => w.X0 > 270).ToList();
            if (ws.Count == 0) ws = lines.FirstOrDefault(l => l.Y > benefBank.Y && l.Y < benefBank.Y + 25)?.Words ?? [];
            var b = string.Join(" ", ws.Select(w => w.Text));
            if (BicRx.IsMatch(b)) r.Beneficiary.BankCode = BicRx.Match(b).Value; else r.Beneficiary.BankName = Bank(ws);
        }
        P.Party(r, "payer", "Plătitor", r.Holder, 0.95, doc.BaseConfidence);
        P.Party(r, "beneficiary", "Beneficiar", r.Beneficiary, 0.95, doc.BaseConfidence);
        if (dest is not null)
        {
            var until = code?.Y ?? dest.Y + 50;
            var ws = lines.Where(l => l.Y > dest.Y - 1 && l.Y < until - 1).SelectMany(l => l.Words)
                .Where(w => w.X0 < 425 && w.Text.Length > 0 && !Regex.IsMatch(P.N(w.Text), @"^(DESTINATIA|PLATII:|N|U)$") && !(w.Yc < dest.Y + 3 && w.X0 < 120))
                .OrderBy(w => Math.Round(w.Yc / 2)).ThenBy(w => w.X0).ToList();
            ws = ws.Where(w => !(Math.Abs(w.Yc - dest.Y) < 3 && !Regex.IsMatch(P.N(dest.Text), "DESTINATIA"))).ToList();
            var purpose = string.Join(" ", ws.Select(w => w.Text));
            r.SetField("purpose", "Destinația plății", purpose, doc.BaseConfidence(PdfLine.Union(ws)), PdfLine.Union(ws));
            var urg = lines.Where(l => l.Y > dest.Y && l.Y < until).SelectMany(l => l.Words).FirstOrDefault(w => w.X0 > 390 && w.Text is "N" or "U");
            if (urg is not null) r.SetField("urgent", "Tipul transferului", urg.Text == "U" ? "URGENT" : "NORMAL", 0.9, urg.Box);
        }
        var ft = doc.Words.FirstOrDefault(w => Regex.IsMatch(w.Text, @"^FT\d{8,}$"));
        if (ft is not null) r.SetField("transaction_code", "Referința tranzacției", ft.Text, 0.95, ft.Box);
        if (code is not null)
        {
            var exec = lines.FirstOrDefault(l => l.Y > code.Y && l.Y < code.Y + 30 && Date(l.Text) is not null);
            if (exec is not null)
            {
                var all = Regex.Matches(exec.Text, @"\d{1,2}\s+[A-Za-zăâîșțşţ]+\s+\d{4}|\d{1,2}[./-]\d{1,2}[./-]\d{2,4}").Select(x => Date(x.Value)).Where(d => d is not null).ToList();
                r.SetField("execution_date", "Data executării", Iso(all.LastOrDefault() ?? Date(exec.Text)), 0.9, exec.Box);
            }
        }
        r.NetTotal = r.Total;
        r.VatTotal = 0;
        r.Supplier = r.Beneficiary;
        r.Buyer = r.Holder;
    }

    private static string? Bank(IEnumerable<PdfWord> words)
    {
        var s = string.Join(" ", words.Select(w => w.Text)).Trim();
        return s.Length == 0 ? null : s;
    }

    private static PartyInfo Party(List<PdfLine> lines, PdfLine? start, double untilY)
    {
        var p = new PartyInfo();
        if (start is null) return p;
        var block = lines.Where(l => l.Y >= start.Y - 2 && l.Y < untilY - 1).ToList();
        var all = block.SelectMany(l => l.Words).ToList();
        p.Iban = all.Select(w => Iban(w.Text)).FirstOrDefault(x => x is not null);
        p.FiscalCode = all.Where(w => w.X0 > 380).Select(w => w.Text).FirstOrDefault(t => Regex.IsMatch(t, @"^\d{13}$"));
        // denumirea: textul din stânga (x < 270), fără etichete; la etichetele ilizibile se ia rândul „(R) …” sau rândul cu ghilimele
        var left = block.SelectMany(l => l.Words).Where(w => w.X0 < 270 && !Regex.IsMatch(P.N(w.Text), @"^(PLATITOR:?|BENEFICIAR:?|CODUL|IBAN|FISCAL:?)$")).ToList();
        var rLine = left.Where(w => w.Text.StartsWith("(R)")).Select(w => Math.Round(w.Yc)).FirstOrDefault();
        var nameWords = rLine > 0 ? left.Where(w => Math.Abs(Math.Round(w.Yc) - rLine) < 2).ToList()
                                  : left.Where(w => !LooksGarbled(w.Text)).ToList();
        p.Name = CleanName(string.Join(" ", nameWords.OrderBy(w => w.Y0).ThenBy(w => w.X0).Select(w => w.Text)));
        p.Box = PdfLine.Union(all);
        return p;
    }

    private static bool LooksGarbled(string t) => t.Any(ch => ch > 0x0250 && ch < 0x0400 || ch is '^' or '>' or '͗') || Regex.IsMatch(t, @"^[A-Za-z/]*[a-z][A-Z][A-Za-z/]*$") && !Regex.IsMatch(t, "[aeiouAEIOU]");
}

// =============================================================================================== facturi și conturi de plată (format liber, ro/ru, inclusiv OCR)

/// <summary>
/// Facturi în format liber (inclusiv „Счет на оплату” / cont de plată și documente scanate): părțile după etichete
/// („Поставщик:”, „Furnizor:”, „Покупатель:”, „Cumpărător:”), rândurile prin potrivirea numerelor (cantitate × preț = sumă).
/// </summary>
internal static class GenericInvoiceParser
{
    private static readonly Regex Units = new(@"^(buc|buc\.|bucăți|bucati|шт|шт\.|kg|кг|l|л|m|м|m2|м2|m3|м3|serv|serv\.|услуга|ore|ora|час|set|компл|t|т|pach|уп|lună|luna|мес)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static void Parse(PdfTextDocument doc, RecognitionResult r, bool proforma)
    {
        r.Kind = proforma ? PdfDocKinds.Proforma : PdfDocKinds.PurchaseInvoice;
        r.Format = proforma ? "Cont de plată / Счет на оплату" : "Factură (format liber" + (doc.Source != "text" ? ", OCR)" : ")");
        foreach (var page in doc.Pages)
            foreach (var pl in page.Lines)
            {
                var merged = MergeThousands(pl.Words);
                pl.Words.Clear();
                pl.Words.AddRange(merged);
            }
        var lines = doc.Lines.ToList();

        // titlul: număr și dată
        var title = lines.FirstOrDefault(l => Regex.IsMatch(P.N(l.Text), @"(СЧЕТ|СЧЁТ|FACTURA|CONT DE PLATA|НАКЛАДНАЯ|INVOICE).*(№|NR\.?|NO\.?)\s*\S+"));
        if (title is not null)
        {
            var m = Regex.Match(title.Text, @"(?:№|[Nn]r\.?|[Nn]o\.?)\s*([A-Za-zА-Яа-я0-9][\w\-/]*)");
            r.DocNumber = m.Success ? m.Groups[1].Value : null;
            r.DocDate = Date(title.Text[(m.Success ? m.Index + m.Length : 0)..]) ?? Date(title.Text);
        }
        if (r.DocNumber is null || !Regex.IsMatch(r.DocNumber, @"\d"))
        {
            r.DocNumber = null;
            var w = doc.Words.FirstOrDefault(x => InvoiceNoRx.IsMatch(x.Text));
            if (w is not null) { r.DocNumber = InvoiceNoRx.Match(w.Text).Value; title ??= lines.FirstOrDefault(l => l.Words.Contains(w)); }
        }
        if (r.DocNumber is null)
        {
            // formularele tipizate tipărite/scanate: seria (2–3 litere) și numărul (7 cifre), lipite sau separate („AAV9933502”, „AAV 8047878”)
            foreach (var l in lines.Take(25))
            {
                var m = Regex.Match(l.Text, @"\b([A-Z]{2,3})\s?(\d{7,9})\b");
                if (!m.Success) continue;
                r.DocNumber = m.Groups[1].Value + m.Groups[2].Value;
                title ??= l;
                break;
            }
        }
        if (r.DocDate is null)
        {
            var dl = lines.FirstOrDefault(l => Regex.IsMatch(P.N(l.Text), @"\b(DATA|ДАТА|DIN|ОТ)\b") && Date(l.Text) is not null);
            r.DocDate = dl is null ? null : Date(dl.Text);
        }
        r.SetField("doc_number", proforma ? "Numărul contului de plată" : "Seria și numărul", r.DocNumber, doc.BaseConfidence(title?.Box), title?.Box);
        r.SetField("doc_date", "Data documentului", Iso(r.DocDate), doc.BaseConfidence(title?.Box), title?.Box);

        // etichetele pot fi precedate de numărul rubricii („1. Furnizor”) și deformate de OCR („Fumizor”, „Cumplrltor”)
        r.Supplier = Party(lines, @"^[\W\dIL]{0,6}(ПОСТАВЩИК|ПРОДАВЕЦ|ИСПОЛНИТЕЛЬ|FU[RM]{1,2}N?[I1L]?Z[O0]R|VANZATOR|PRESTATOR|EXPEDITOR)");
        r.Buyer = Party(lines, @"^[\W\dIL]{0,6}(ПОКУПАТЕЛЬ|ПЛАТЕЛЬЩИК|ЗАКАЗЧИК|CUMP\S{0,3}R\S{0,3}TOR|BENEFICIAR|CLIENT|DESTINATAR)");
        if (r.Buyer.FiscalCode is null && r.Supplier.FiscalCode is not null && r.Supplier.Box is { } sb)
        {
            // formularul tipizat: cumpărătorul este rubrica următoare; eticheta lui poate lipsi din OCR — se ia rândul cu alt cod fiscal valid
            var next = lines.Where(l => l.Page == sb.Page && l.Y > sb.Y1 + 2 && l.Y < sb.Y1 + 60)
                .FirstOrDefault(l => FiscalRx.Matches(l.Text).Select(m => m.Value).Any(v => v != r.Supplier.FiscalCode && IdnoValid(v)));
            if (next is not null)
            {
                var b = Party([next], ".");
                b.FiscalCode = FiscalRx.Matches(next.Text).Select(m => m.Value).First(v => v != r.Supplier.FiscalCode && IdnoValid(v));
                r.Buyer = b;
            }
        }
        // IBAN-ul și BIC-ul furnizorului din „Образец заполнения платежного поручения” sau din rechizitele bancare
        if (r.Supplier.Iban is null)
        {
            var iw = doc.Words.FirstOrDefault(w => Iban(w.Text) is { } x && x != r.Buyer.Iban);
            r.Supplier.Iban = iw is null ? null : Iban(iw.Text);
        }
        if (r.Supplier.BankCode is null)
        {
            var bic = doc.Words.Select(w => w.Text).FirstOrDefault(t => BicRx.IsMatch(t));
            r.Supplier.BankCode = bic is null ? null : BicRx.Match(bic).Value;
        }
        P.Party(r, "supplier", "Furnizor", r.Supplier, 0.9, doc.BaseConfidence);
        P.Party(r, "buyer", "Cumpărător", r.Buyer, 0.9, doc.BaseConfidence);

        // totaluri
        var totalWithVat = lines.LastOrDefault(l => Regex.IsMatch(P.N(l.Text), @"ИТОГО С НДС|ВСЕГО С НДС|TOTAL CU TVA|TOTAL DE PLATA|TOTAL GENERAL|ВСЕГО К ОПЛАТЕ"));
        var vatLine = lines.LastOrDefault(l => Regex.IsMatch(P.N(l.Text), @"В Т\.\s*Ч\.\s*НДС|ВТ\.Ч\. НДС|INCLUSIV TVA|IN TOTAL TVA|СУММА НДС|^TVA\b|TOTAL TVA"));
        var total = lines.FirstOrDefault(l => Regex.IsMatch(P.N(l.Text), @"^(\d{1,2}\.\s*)?(ИТОГО|ВСЕГО|TOTAL)\b") && l != totalWithVat && l != vatLine);
        decimal? Last(PdfLine? l) => l?.Words.Select(w => Number(w.Text)).LastOrDefault(n => n is not null && n != 20 && n != 8);
        var vatText = vatLine is null ? null : P.N(vatLine.Text);
        var includes = vatText is not null && Regex.IsMatch(vatText, @"В Т\.\s*Ч|ВТ\.Ч|INCLUSIV");
        r.Total = Last(totalWithVat) ?? Last(total);
        r.VatTotal = Last(vatLine);
        if (vatLine is null && totalWithVat is null && total is not null)
        {
            // rândul „11. TOTAL” al formularului tipizat: valoare fără TVA, TVA, valoare cu TVA (ultimele trei sume)
            var sums = total.Words.Where(w => w.Text.Contains(',') || w.Text.Contains('.')).Select(w => Number(w.Text)).Where(n => n is > 0).Select(n => n!.Value).ToList();
            if (sums.Count >= 3 && Math.Abs(sums[^3] + sums[^2] - sums[^1]) <= 0.02m) { r.NetTotal = sums[^3]; r.VatTotal = sums[^2]; r.Total = sums[^1]; vatLine = total; }
        }
        r.NetTotal ??= r.Total is not null && r.VatTotal is not null ? r.Total - r.VatTotal : null;
        r.SetField("total", "Total de plată", Money(r.Total), doc.BaseConfidence((totalWithVat ?? total)?.Box), (totalWithVat ?? total)?.Box);
        r.SetField("vat_total", "Total TVA", Money(r.VatTotal), doc.BaseConfidence(vatLine?.Box), vatLine?.Box);
        r.SetField("net_total", "Total fără TVA", Money(r.NetTotal), r.NetTotal is null ? 0 : 0.9, source: "calc", note: "Calculat: total − TVA.");
        var mdl = doc.Words.Any(w => w.Text is "MDL" or "lei" or "леев" or "лей");
        r.Currency = doc.Words.FirstOrDefault(w => w.Text is "EUR" or "USD" or "RON" or "RUB" or "UAH")?.Text ?? "MDL";
        r.SetField("currency", "Valuta", r.Currency, mdl || r.Currency != "MDL" ? 0.9 : 0.6);

        // rânduri
        var tableTop = lines.FirstOrDefault(l => Regex.IsMatch(P.N(l.Text), @"(ТОВАР|НАИМЕНОВАНИЕ|DENUMIRE|DENUMIREA)") && Regex.IsMatch(P.N(l.Text), @"(КОЛ|CANT|ЦЕНА|PRET|СУММА|SUMA|VALOARE)"));
        var tableBottom = new[] { total, totalWithVat, vatLine }.Where(l => l is not null).Select(l => (l!.Page, l.Y)).DefaultIfEmpty((Page: int.MaxValue, Y: 0.0)).Min();
        foreach (var l in lines)
        {
            if (tableTop is not null && (l.Page < tableTop.Page || (l.Page == tableTop.Page && l.Y <= tableTop.Y + 3))) continue;
            if (l.Page > tableBottom.Page || (l.Page == tableBottom.Page && l.Y >= tableBottom.Y - 1)) continue;
            var line = Row(l, includes);
            if (line is not null) { line.Confidence = Math.Min(line.Confidence, doc.BaseConfidence(l.Box)); r.Lines.Add(line); }
        }
        if (r.Lines.Count > 0 && r.Lines.All(x => x.Note?.Contains("include TVA") == true)) r.Warnings.Add("Prețurile includ TVA (TVA extrasă din preț).");
        if (vatLine is not null)
        {
            var rateM = Regex.Match(vatLine.Text, @"(\d{1,2})\s*%");
            if (rateM.Success) r.SetField("vat_rate", "Cota TVA", rateM.Groups[1].Value + "%", 0.9, vatLine.Box);
        }
        var terms = lines.FirstOrDefault(l => Regex.IsMatch(P.N(l.Text), @"ДЕЙСТВИТЕЛЕН ДО|TERMEN DE PLATA|VALABIL PANA"));
        if (terms is not null)
        {
            r.PaymentTerms = terms.Text;
            r.SetField("payment_terms", "Termen de plată / valabilitate", terms.Text, 0.9, terms.Box);
        }
    }

    private static PartyInfo Party(List<PdfLine> lines, string labelRx)
    {
        var l = lines.FirstOrDefault(x => Regex.IsMatch(P.N(x.Text), labelRx));
        var p = new PartyInfo();
        if (l is null) return p;
        var text = l.Text;
        var colon = text.IndexOf(':');
        var body = colon >= 0 ? text[(colon + 1)..] : text;
        p.Box = l.Box;
        var fc = Regex.Match(body, @"(?:C/F|c/f|c\.f\.|IDNO|ИНН|ф\.к\.|cod fiscal)[:\s]*(\d{13})", RegexOptions.IgnoreCase);
        p.FiscalCode = fc.Success ? fc.Groups[1].Value : FiscalRx.Match(body) is { Success: true } m ? m.Value : null;
        var vat = Regex.Match(body, @"(?:Cod TVA|код НДС|TVA)[:\s]*(\d{7})", RegexOptions.IgnoreCase);
        p.VatCode = vat.Success ? vat.Groups[1].Value : null;
        p.Iban = Iban(body);
        var parts = body.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList();
        // fără eticheta rubricii rămasă în text („1. Furnizor.”, „2. Cumpărător/beneficiar.”) și fără fragmente de rechizite în locul denumirii
        var name = Regex.Replace(parts.FirstOrDefault() ?? "",
            @"^[\W\dIL]{0,6}(FU[RM]{1,2}N?[I1L]?Z[O0]R|CUMP\S{0,3}R\S{0,3}TOR\S*|BENEFICIAR\S*|ПОСТАВЩИК|ПОКУПАТЕЛЬ|ПРОДАВЕЦ)[\s\.:/]*", "", RegexOptions.IgnoreCase).Trim();
        p.Name = Regex.IsMatch(name, @"^(c\.?\s?f|nr\.?\s?TVA|cod)", RegexOptions.IgnoreCase) || name.Length < 3 ? null : CleanName(name);
        var addr = parts.Skip(1).Where(x => !Regex.IsMatch(x, @"(C/F|IDNO|ИНН|Cod TVA|код НДС|тел|tel|MD\d{2})", RegexOptions.IgnoreCase)).ToList();
        p.Address = addr.Count == 0 ? null : string.Join(", ", addr);
        return p;
    }

    /// <summary>
    /// Un rând de tabel: numerele din dreapta denumirii se potrivesc pe ipoteze (cant., preț, [cotă], [TVA], sumă / total)
    /// până când cantitate × preț = sumă (toleranță de rotunjire). Rândurile care nu se potrivesc nu sunt luate.
    /// </summary>
    private static ExtractedLine? Row(PdfLine l, bool pricesIncludeVat)
    {
        var words = l.Words;
        if (words.Count < 3) return null;
        var numIdx = words.Select((w, i) => (w, i)).Where(x => Number(x.w.Text) is not null && !x.w.Text.EndsWith('%')).Select(x => x.i).ToList();
        if (numIdx.Count < 3) return null;
        var rateWord = words.FirstOrDefault(w => Regex.IsMatch(w.Text, @"^\d{1,2}([.,]\d+)?%$"));
        decimal? rate = rateWord is null ? null : Number(rateWord.Text);
        var unitIdx = words.FindIndex(w => Units.IsMatch(w.Text));
        // variantele de „coadă” numerică (de la cantitate încolo): întâi numărul dinaintea unității de măsură, apoi ultimele 6…3 numere
        var tails = new List<List<int>>();
        if (unitIdx > 0 && Number(words[unitIdx - 1].Text) is not null) tails.Add(numIdx.Where(i => i >= unitIdx - 1).ToList());
        for (var take = Math.Min(6, numIdx.Count); take >= 3; take--) tails.Add(numIdx.TakeLast(take).ToList());
        foreach (var tail in tails.Where(t => t.Count >= 3))
        {
            var n = tail.Select(i => Number(words[i].Text)!.Value).ToList();
            var line = Solve(n, rate, pricesIncludeVat);
            if (line is null) continue;
            var first = tail[0];
            var nameWords = words.Take(first).Where(w => w != rateWord).ToList();
            if (nameWords.Count > 0 && Regex.IsMatch(nameWords[0].Text, @"^\d{1,3}\.?$")) nameWords.RemoveAt(0);   // numărul de ordine
            line.Name = string.Join(" ", nameWords.Select(w => w.Text)).Trim();
            if (line.Name.Length == 0) return null;
            line.Unit = unitIdx >= 0 ? words[unitIdx].Text : null;
            line.Box = l.Box;
            return line;
        }
        return null;
    }

    private static bool Near(decimal a, decimal b, decimal tol = 0.02m) => Math.Abs(a - b) <= tol + Math.Abs(b) * 0.0005m;

    private static ExtractedLine? Solve(List<decimal> n, decimal? rate, bool incl)
    {
        decimal Vat(decimal baseAmt, decimal r) => decimal.Round(baseAmt * r / 100, 2, MidpointRounding.AwayFromZero);
        decimal VatIn(decimal gross, decimal r) => decimal.Round(gross * r / (100 + r), 2, MidpointRounding.AwayFromZero);
        var q = n[0];
        var p = n[1];
        if (q <= 0 || p < 0) return null;
        var gross = decimal.Round(q * p, 2, MidpointRounding.AwayFromZero);
        var rr = rate ?? 20m;
        switch (n.Count)
        {
            case >= 5 when Near(gross, n[2]) && Near(n[2] + n[3], n[4]):   // cant, preț, sumă, TVA, total
                return new ExtractedLine { Quantity = q, Price = p, Amount = n[2], VatAmount = n[3], Total = n[4], VatRate = rate ?? (n[2] == 0 ? null : decimal.Round(n[3] / n[2] * 100)), Confidence = 0.97 };
            case >= 4 when Near(gross, n[^1]) && Near(VatIn(n[^1], rr), n[^2]):   // cant, preț, TVA inclusă, total (preț cu TVA)
                return new ExtractedLine { Quantity = q, Price = p, Amount = n[^1] - n[^2], VatAmount = n[^2], Total = n[^1], VatRate = rr, Confidence = 0.95, Note = "Prețul include TVA." };
            case >= 4 when Near(gross, n[2]) && Near(Vat(n[2], rr), n[3]):   // cant, preț, sumă, TVA
                return new ExtractedLine { Quantity = q, Price = p, Amount = n[2], VatAmount = n[3], Total = n[2] + n[3], VatRate = rr, Confidence = 0.93 };
            case >= 3 when Near(gross, n[2]):
                if (incl && rate is not null)
                {
                    var v = VatIn(n[2], rr);
                    return new ExtractedLine { Quantity = q, Price = p, Amount = n[2] - v, VatAmount = v, Total = n[2], VatRate = rr, Confidence = 0.85, Note = "Prețul include TVA (TVA calculată)." };
                }
                return new ExtractedLine { Quantity = q, Price = p, Amount = n[2], VatAmount = 0, Total = n[2], VatRate = rate, Confidence = 0.85 };
        }
        return null;
    }
}
