namespace CE.Platform.Documents;

/// <summary>Jurnalele specializate (1C: журналы документов). Un document aparține exact unuia.</summary>
public static class Journals
{
    public const string Purchases = "purchases", Sales = "sales", Bank = "bank", Cash = "cash", Stock = "stock", Operations = "operations",
        Assets = "assets", Payroll = "payroll", Unclassified = "unclassified";

    public static string NameOf(string key) => key switch
    {
        Purchases => "Achiziții",
        Sales => "Vânzări",
        Bank => "Bancă",
        Cash => "Casă",
        Stock => "Gestiune",
        Operations => "Operațiuni contabile",
        Assets => "Mijloace fixe",
        Payroll => "Salarii",
        _ => "Documente neclasificate",
    };
}

/// <summary>Ce arată înregistrările contabile ale unui document (folosit pentru confirmarea clasificării).</summary>
public sealed record EntrySignature(bool Cash, bool Bank, bool Sale, bool Purchase, bool Stock, bool FixedAsset, bool Salary, int Entries);

/// <summary>
/// Repartizarea documentelor pe jurnale (D-067).
/// Documentele create în program au tipul lor. Documentele importate din 1C 7.7 se repartizează după tipul de document 1C
/// (numele din metadatele configurației, păstrat în <c>doc.document.source_type</c>), iar pentru jurnalele cu bani și mărfuri
/// tipul trebuie confirmat de înregistrări (casa — 241, banca — 242/243, vânzarea — 22x cu 61x, achiziția — 521/522).
/// Un tip necunoscut sau neconfirmat rămâne „neclasificat”, cu motivul; documentul nu se modifică.
/// </summary>
public static class JournalClassifier
{
    /// <summary>Tipurile de documente din configurația 1C analizată (RESEARCH, metadate) → jurnalul propus.</summary>
    public static readonly IReadOnlyDictionary<string, string> OneCTypes = new Dictionary<string, string>
    {
        // achiziții
        ["ПоступлениеТМЦ"] = Journals.Purchases, ["АктЗакупки"] = Journals.Purchases,
        // vânzări (ТовароТрансНакл are sinonimul „Factura” în configurație)
        ["ТовароТрансНакл"] = Journals.Sales, ["АктВыполненыхРабот"] = Journals.Sales, ["СчетК_Оплате"] = Journals.Sales,
        ["ЧекККМ"] = Journals.Sales, ["ФискОтчет"] = Journals.Sales, ["ЧекПОСтерминала"] = Journals.Sales,
        // bancă
        ["ОбработкаБанка"] = Journals.Bank, ["ОбработкаБанкаВал"] = Journals.Bank, ["ПлатежноеПоручение"] = Journals.Bank,
        ["ПлатежноеПоручениеВал"] = Journals.Bank, ["Ordin_de_Plata"] = Journals.Bank, ["Ordin_de_Plata1"] = Journals.Bank,
        ["Ordin_de_plata_in_valuta"] = Journals.Bank, ["Trezoreria"] = Journals.Bank,
        // casă
        ["ПриходныйОрдер"] = Journals.Cash, ["ПриходныйОрдерВал"] = Journals.Cash, ["РасходныйОрдер"] = Journals.Cash,
        ["РасходныйОрдерВал"] = Journals.Cash, ["ОбработкаКассы"] = Journals.Cash, ["Квитанция"] = Journals.Cash,
        ["ВедомостьНаВыплату"] = Journals.Cash,
        // generațiile vechi ale configurației (bazele 2007–2019): alte nume pentru aceleași documente
        ["ПриходныйКассовый"] = Journals.Cash, ["РасходныйКассовый"] = Journals.Cash,
        ["ВыпискиБанка"] = Journals.Bank,
        ["ПрихНалоговаяНакладна"] = Journals.Purchases, ["ПриходнаяНакладная"] = Journals.Purchases, ["НакладнаяНаВозвратПос"] = Journals.Purchases,
        ["РасхНалоговаяНакладна"] = Journals.Sales,
        ["ПередачаВРозницуСум"] = Journals.Stock, ["ВозвратИзРознСум"] = Journals.Stock, ["АктНаСписание"] = Journals.Stock, ["ПриходБСО"] = Journals.Stock,
        ["Начисления"] = Journals.Payroll, ["Выдача"] = Journals.Payroll, ["Льготы"] = Journals.Payroll,
        ["Закрытие821"] = Journals.Operations, ["Открытие821"] = Journals.Operations, ["Закрытие7и6"] = Journals.Operations,
        ["РасчетСредПроц"] = Journals.Operations, ["ВводОстатков"] = Journals.Operations, ["СборНаОбъектыТорговли"] = Journals.Operations,
        // decontul de avans privește titularii de avans (532), nu casa
        ["АвансовыйОтчет"] = Journals.Operations,
        // gestiune
        ["НаклНаПеремещение"] = Journals.Stock, ["ИнвентаризационнаяОпись"] = Journals.Stock, ["Форма29"] = Journals.Stock,
        ["АктНаСписаниеМБП"] = Journals.Stock, ["ВводВЭкплуатациюМБП"] = Journals.Stock, ["СписаниеШин"] = Journals.Stock,
        ["ЗаменаАвтошин"] = Journals.Stock, ["АктСнятияШин"] = Journals.Stock, ["АктУстановкиШинИАккумуряторов"] = Journals.Stock,
        ["ИзносШинИАккумуляторов"] = Journals.Stock, ["АктПроизводства"] = Journals.Stock, ["ГотоваяПродукция"] = Journals.Stock,
        ["АктРазделки"] = Journals.Stock, ["Состав"] = Journals.Stock, ["СписаниеНаСебестоимость"] = Journals.Stock,
        ["РасчетСебестоимости"] = Journals.Stock, ["ОбработкаНезавершПрод"] = Journals.Stock, ["ПутевойЛист"] = Journals.Stock,
        // mijloace fixe
        ["ВводВЭкплуатациюОС"] = Journals.Assets, ["НачислениеИзносаОС"] = Journals.Assets, ["НачислениеИзносаНМА"] = Journals.Assets,
        // salarii
        ["ЗарплатаНачисление"] = Journals.Payroll, ["ЗарплатаВыплата"] = Journals.Payroll, ["РасчетБольничных"] = Journals.Payroll,
        ["РасчетОтпускных"] = Journals.Payroll, ["Табель"] = Journals.Payroll, ["ТабельРабВремени"] = Journals.Payroll,
        ["ПриказКадровый"] = Journals.Payroll, ["ТрудовойДоговор"] = Journals.Payroll,
        // operațiuni contabile (operații, închideri, taxe și declarații, registre)
        ["Операция"] = Journals.Operations, ["ЗакрытиеКвартала"] = Journals.Operations, ["ЗакрытиеСчетов"] = Journals.Operations,
        ["РасчетКурсовойРазницы"] = Journals.Operations, ["ЗакрытиеАвансов"] = Journals.Operations,
        ["СписаниеРасходовБудущихПериодов"] = Journals.Operations, ["РаспределениеЗатрат"] = Journals.Operations,
        ["DeclaratieTVA"] = Journals.Operations, ["TaxaPentruUnitatileComerciale"] = Journals.Operations, ["НалогНаВоду"] = Journals.Operations,
        ["СборНаБлагоустройство"] = Journals.Operations, ["TL13"] = Journals.Operations, ["РасчетНалогаНаНедвижимость"] = Journals.Operations,
        ["КнигаПокупок"] = Journals.Operations, ["КнигаПродаж"] = Journals.Operations, ["КнигаПродаж1"] = Journals.Operations,
        ["КнигаАктовЗакупки"] = Journals.Operations, ["ПереносОстатков"] = Journals.Operations, ["ЗаменаСчетов"] = Journals.Operations,
        ["ЗаменаСчетов2"] = Journals.Operations,
    };

    public static string OfNativeType(string docType) => docType switch
    {
        DocumentTypes.GoodsReceipt => Journals.Purchases,
        DocumentTypes.SalesInvoice => Journals.Sales,
        DocumentTypes.BankStatement or DocumentTypes.PaymentOrder => Journals.Bank,
        DocumentTypes.CashReceipt or DocumentTypes.CashPayment => Journals.Cash,
        DocumentTypes.StockTransfer or DocumentTypes.StockWriteOff or DocumentTypes.InventoryCount => Journals.Stock,
        _ when DocumentTypes.AssetTypes.Contains(docType) => Journals.Assets,
        _ when DocumentTypes.PayrollTypes.Contains(docType) => Journals.Payroll,
        _ => Journals.Operations,   // operație manuală, închideri
    };

    /// <summary>Jurnalul documentului și, pentru cele neclasificate, motivul.</summary>
    public static (string Journal, string? Reason) Classify(string docType, string? sourceType, EntrySignature sig)
    {
        // copia (F9) unui document 1C este o operație cu tipul 1C de origine: rămâne în jurnalul originalului
        var oneC = docType == DocumentTypes.Import1C || (docType == DocumentTypes.ManualOperation && !string.IsNullOrEmpty(sourceType));
        if (!oneC) return (OfNativeType(docType), null);
        if (string.IsNullOrEmpty(sourceType) || !OneCTypes.TryGetValue(sourceType, out var j))
            return (Journals.Unclassified, $"tipul de document 1C „{sourceType}” nu are jurnal stabilit");
        var (ok, need) = j switch
        {
            Journals.Cash => (sig.Cash, "înregistrări pe contul casei (241)"),
            Journals.Bank => (sig.Bank, "înregistrări pe conturile bancare (242/243)"),
            Journals.Sales => (sig.Sale, "înregistrări de vânzare (creanțe 22x cu venituri 61x, în orice sens — inclusiv retururi)"),
            Journals.Purchases => (sig.Purchase, "decontări cu furnizorii (521/522, în orice sens — inclusiv retururi)"),
            _ => (true, ""),
        };
        return ok ? (j, null)
            : (Journals.Unclassified, $"tipul 1C „{sourceType}” indică jurnalul „{Journals.NameOf(j)}”, dar documentul nu are {need}");
    }

    /// <summary>Desparte numărul în serie (prefixul de litere) și număr: „EAA000801381” → („EAA”, „000801381”).</summary>
    public static (string Series, string Number) SplitNumber(string number)
    {
        var n = number.Trim();
        var i = 0;
        while (i < n.Length && char.IsLetter(n[i])) i++;
        return i == 0 || i == n.Length ? ("", n) : (n[..i], n[i..].TrimStart(' ', '-', '/'));
    }
}

/// <summary>Denumirile românești ale tipurilor de documente 1C (traduceri ale numelor/sinonimelor din metadate; necunoscutele rămân ca în 1C).</summary>
public static class OneCDocNames
{
    private static readonly Dictionary<string, string> Names = new()
    {
        ["Операция"] = "Operație", ["ОбработкаБанка"] = "Extras bancar", ["ОбработкаБанкаВал"] = "Extras bancar în valută",
        ["ПлатежноеПоручение"] = "Ordin de plată", ["ПлатежноеПоручениеВал"] = "Ordin de plată în valută", ["Ordin_de_Plata"] = "Ordin de plată",
        ["Ordin_de_Plata1"] = "Ordin de plată", ["Ordin_de_plata_in_valuta"] = "Ordin de plată în valută",
        ["ПоступлениеТМЦ"] = "Recepția mărfurilor (factură de achiziție)", ["АктЗакупки"] = "Act de achiziție",
        ["ТовароТрансНакл"] = "Factură de vânzare", ["АктВыполненыхРабот"] = "Act de lucrări executate", ["СчетК_Оплате"] = "Cont de plată",
        ["ПриходныйОрдер"] = "Dispoziție de încasare", ["ПриходныйОрдерВал"] = "Dispoziție de încasare în valută",
        ["РасходныйОрдер"] = "Dispoziție de plată", ["РасходныйОрдерВал"] = "Dispoziție de plată în valută",
        ["АвансовыйОтчет"] = "Decont de avans", ["НачислениеИзносаОС"] = "Amortizarea mijloacelor fixe", ["ВводВЭкплуатациюОС"] = "Punerea în funcțiune a MF",
        ["НачислениеИзносаНМА"] = "Amortizarea imobilizărilor necorporale", ["ЗакрытиеКвартала"] = "Închiderea perioadei", ["ЗакрытиеСчетов"] = "Închiderea conturilor",
        ["КнигаПокупок"] = "Registrul cumpărărilor", ["КнигаПродаж"] = "Registrul vânzărilor", ["ВводВЭкплуатациюМБП"] = "Darea în exploatare OMVSD",
        ["АктНаСписаниеМБП"] = "Casarea OMVSD", ["ЗарплатаНачисление"] = "Calculul salariului", ["ЗарплатаВыплата"] = "Plata salariului",
        ["НаклНаПеремещение"] = "Transfer între gestiuni", ["ИнвентаризационнаяОпись"] = "Inventariere", ["Форма29"] = "Act de casare",
        ["РасчетКурсовойРазницы"] = "Diferențe de curs", ["ЗакрытиеАвансов"] = "Închiderea avansurilor",
        ["ПриходныйКассовый"] = "Dispoziție de încasare", ["РасходныйКассовый"] = "Dispoziție de plată", ["ВыпискиБанка"] = "Extras bancar",
        ["ПрихНалоговаяНакладна"] = "Factură fiscală primită (achiziție)", ["РасхНалоговаяНакладна"] = "Factură fiscală emisă (vânzare)",
        ["ПриходнаяНакладная"] = "Factură de intrare", ["НакладнаяНаВозвратПос"] = "Retur către furnizor",
        ["ПередачаВРозницуСум"] = "Transfer în comerțul cu amănuntul", ["ВозвратИзРознСум"] = "Retur din comerțul cu amănuntul",
        ["АктНаСписание"] = "Act de casare", ["ПриходБСО"] = "Intrarea formularelor cu regim special",
        ["Начисления"] = "Calcule salariale", ["Выдача"] = "Achitarea salariilor", ["Льготы"] = "Scutiri",
        ["ВводОстатков"] = "Introducerea soldurilor", ["СборНаОбъектыТорговли"] = "Taxa pentru unitățile comerciale",
        ["СборНаБлагоустройство"] = "Taxa pentru amenajarea teritoriului", ["Закрытие821"] = "Închiderea 821", ["Открытие821"] = "Deschiderea 821",
        ["Закрытие7и6"] = "Închiderea claselor 6 și 7", ["РасчетСредПроц"] = "Calculul procentului mediu",
    };

    public static string Ro(string oneCType) => Names.GetValueOrDefault(oneCType, oneCType);
}
