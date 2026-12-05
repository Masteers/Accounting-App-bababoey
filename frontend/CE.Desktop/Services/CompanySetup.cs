using System.Text.Json;
using CE.Platform.Catalogs;
using CE.Platform.Common;
using CE.Platform.Companies;

namespace CE.Desktop.Services;

/// <summary>
/// Aplică fișierul JSON cu datele reale ale unei firme: firma (căutată după codul fiscal, fără duplicate), persoanele responsabile
/// și conturile bancare (căutate după IBAN). Valorile lipsă (null/gol) nu suprascriu datele existente și nu se inventează.
/// </summary>
public static class CompanySetup
{
    public static async Task<List<string>> ApplyAsync(AppServices s, JsonElement root)
    {
        var log = new List<string>();
        var j = root.GetProperty("company");
        string? Str(JsonElement e, string name) =>
            e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(v.GetString()) ? v.GetString()!.Trim() : null;

        var fiscal = Str(j, "fiscalCode") ?? throw new ValidationException(["Fișierul nu conține codul fiscal (IDNO) al firmei."]);
        var existing = (await s.Companies.ListAsync(includeMarkedDeleted: true)).Where(x => x.FiscalCode == fiscal).OrderBy(x => x.IsMarkedDeleted).FirstOrDefault();
        var co = existing is null ? new Company() : await s.Companies.GetAsync(existing.Id);
        if (co.IsMarkedDeleted) throw new ValidationException([$"Firma cu codul fiscal {fiscal} există, dar este marcată pentru ștergere; refaceți-o din Справочник → Организации."]);

        void Set(string name, Action<string> apply) { var v = Str(j, name); if (v is not null) apply(v); }
        Set("name", v => co.Name = v);
        Set("fullName", v => co.FullName = v);
        Set("legalForm", v => co.LegalForm = v);
        co.FiscalCode = fiscal;
        Set("vatCode", v => co.VatCode = v);
        if (j.TryGetProperty("isVatPayer", out var vp) && vp.ValueKind is JsonValueKind.True or JsonValueKind.False) co.IsVatPayer = vp.GetBoolean();
        Set("legalAddress", v => co.LegalAddress = v);
        Set("postalAddress", v => co.PostalAddress = v);
        Set("phone", v => co.Phone = v);
        Set("email", v => co.Email = v);
        Set("taxInspectorate", v => co.TaxInspectorate = v);
        Set("functionalCurrency", v => co.FunctionalCurrency = v);
        Set("country", v => co.Country = v);
        Set("locality", v => co.Locality = v);
        Set("cuatm", v => co.Cuatm = v);
        Set("caem", v => co.Caem = v);
        Set("cnasCode", v => co.CnasCode = v);
        Set("taxRegime", v => co.TaxRegime = v);
        Set("registrationDate", v => co.RegistrationDate = DateOnly.ParseExact(v, "yyyy-MM-dd"));
        co = await s.Companies.SaveAsync(co);
        log.Add($"{(existing is null ? "Creată" : "Actualizată")} firma „{co.Name}” (IDNO {co.FiscalCode}), id {co.Id}.");

        var from = co.RegistrationDate ?? new DateOnly(2000, 1, 1);
        if (root.TryGetProperty("responsible", out var resp))
        {
            foreach (var (prop, key) in new[] { ("director", CompanySettingKeys.Director), ("chiefAccountant", CompanySettingKeys.ChiefAccountant), ("cashier", CompanySettingKeys.Cashier) })
            {
                var v = Str(resp, prop);
                if (v is null) continue;
                if (await s.Settings.GetAsync(co.Id, key, DateOnly.FromDateTime(DateTime.Today)) == v) continue;
                await s.Settings.SetAsync(co.Id, key, from, v);
                log.Add($"  {prop}: {v}");
            }
        }

        if (root.TryGetProperty("bankAccounts", out var banks) && banks.ValueKind == JsonValueKind.Array)
        {
            var list = await s.Catalogs.ListAsync(co.Id, "bank_account", includeMarkedDeleted: false);
            foreach (var b in banks.EnumerateArray())
            {
                var iban = Str(b, "iban")?.Replace(" ", "").ToUpperInvariant();
                if (iban is null) continue;
                var found = list.FirstOrDefault(x => string.Equals(x["iban"] as string, iban, StringComparison.OrdinalIgnoreCase));
                var item = found is null ? new CatalogItem() : await s.Catalogs.GetAsync(co.Id, "bank_account", found.Base.Id);
                item.Base.Name = Str(b, "name") ?? iban;
                item["iban"] = iban;
                if (Str(b, "bic") is { } bic) item["bic"] = bic;
                if (Str(b, "bankName") is { } bn) item["bank_name"] = bn;
                item["currency_code"] = Str(b, "currency") ?? co.FunctionalCurrency;
                await s.Catalogs.SaveAsync(co.Id, "bank_account", item);
                log.Add($"  cont bancar {(found is null ? "adăugat" : "actualizat")}: {iban}");
            }
        }

        if (root.TryGetProperty("necesare", out var need) && need.ValueKind == JsonValueKind.Array)
            foreach (var n in need.EnumerateArray()) log.Add("  NECESAR: " + n.GetString());
        if (root.TryGetProperty("discrepante", out var disc) && disc.ValueKind == JsonValueKind.Array)
            foreach (var d in disc.EnumerateArray()) log.Add("  DISCREPANȚĂ: " + d.GetString());
        return log;
    }
}
