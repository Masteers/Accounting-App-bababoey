using CE.Application;
using CE.Infrastructure.Db;
using CE.Platform.Common;
using CE.Platform.Companies;
using Dapper;
using Npgsql;

namespace CE.Infrastructure.Services;

public sealed class CompanyService(Database db, AppSession session) : ICompanyService
{
    private const string Columns = """
        id, name, full_name, legal_form, fiscal_code, vat_code, is_vat_payer, legal_address, postal_address,
        phone, email, tax_inspectorate, functional_currency, is_marked_deleted, row_version
        """;

    public async Task<IReadOnlyList<CompanyListItem>> ListAsync(bool includeMarkedDeleted, CancellationToken ct = default)
    {
        var user = session.RequireUser();
        await using var c = await db.OpenAsync(ct);
        var rows = await c.QueryAsync<CompanyListItem>($"""
            select id, name, legal_form, fiscal_code, vat_code, is_vat_payer, is_marked_deleted
              from core.company co
             where (@all or not is_marked_deleted)
               and (@admin or exists (select 1 from core.user_company uc where uc.company_id = co.id and uc.user_id = @uid))
             order by lower(name)
            """, new { all = includeMarkedDeleted, admin = user.IsAdmin, uid = user.Id });
        return rows.AsList();
    }

    public async Task<Company> GetAsync(Guid id, CancellationToken ct = default)
    {
        await using var c = await db.OpenAsync(ct);
        await Access.EnsureCompanyAsync(session, c, null, id);
        return await c.QuerySingleAsync<Company>($"select {Columns} from core.company where id=@id", new { id });
    }

    public async Task<Company> SaveAsync(Company company, CancellationToken ct = default)
    {
        session.Demand(Permissions.EditCompanies);
        company = company.Clone();
        company.EnsureValid();
        var user = session.RequireUser();
        try
        {
            return await db.InTransactionAsync(async (c, tx) =>
            {
                if (!await c.ExecuteScalarAsync<bool>("select exists(select 1 from core.currency where code=@FunctionalCurrency)", company, tx))
                    throw new ValidationException([$"Valuta {company.FunctionalCurrency} nu există în nomenclatorul de valute."]);

                if (company.IsNew)
                {
                    company.Id = company.Id == Guid.Empty ? Ids.New() : company.Id;
                    await c.ExecuteAsync("""
                        insert into core.company (id, name, full_name, legal_form, fiscal_code, vat_code, is_vat_payer,
                               legal_address, postal_address, phone, email, tax_inspectorate, functional_currency,
                               is_marked_deleted, created_by, row_version)
                        values (@Id, @Name, @FullName, @LegalForm, @FiscalCode, @VatCode, @IsVatPayer,
                               @LegalAddress, @PostalAddress, @Phone, @Email, @TaxInspectorate, @FunctionalCurrency,
                               false, @uid, 1)
                        """, new DynamicParameters(company).Also(p => p.Add("uid", user.Id)), tx);
                    if (!user.IsAdmin)  // cine creează firma primește acces la ea
                        await c.ExecuteAsync("insert into core.user_company (user_id, company_id) values (@u, @c)",
                            new { u = user.Id, c = company.Id }, tx);
                    company.RowVersion = 1;
                    // fiecare firmă nouă primește planul general de conturi al RM (șablonul din migrarea 0003)
                    await c.ExecuteAsync("select acc.copy_chart_template(@Id)", company, tx);
                    await Audit.WriteAsync(c, tx, user.Id, company.Id, "create", "company", company.Id.ToString(), null, company, session.ClientInfo);
                    return company;
                }

                await Access.EnsureCompanyAsync(session, c, tx, company.Id);
                var old = await c.QuerySingleOrDefaultAsync<Company>(
                    $"select {Columns} from core.company where id=@Id for update", company, tx) ?? throw new NotFoundException("Firma");
                if (old.RowVersion != company.RowVersion) throw new ConcurrencyException("Firma");
                await c.ExecuteAsync("""
                    update core.company set name=@Name, full_name=@FullName, legal_form=@LegalForm, fiscal_code=@FiscalCode,
                           vat_code=@VatCode, is_vat_payer=@IsVatPayer, legal_address=@LegalAddress, postal_address=@PostalAddress,
                           phone=@Phone, email=@Email, tax_inspectorate=@TaxInspectorate, functional_currency=@FunctionalCurrency,
                           updated_at=now(), updated_by=@uid, row_version=row_version+1
                     where id=@Id
                    """, new DynamicParameters(company).Also(p => p.Add("uid", user.Id)), tx);
                company.IsMarkedDeleted = old.IsMarkedDeleted;
                company.RowVersion = old.RowVersion + 1;
                await Audit.WriteAsync(c, tx, user.Id, company.Id, "update", "company", company.Id.ToString(), old, company, session.ClientInfo);
                return company;
            }, ct: ct);
        }
        catch (PostgresException e) when (Access.IsUniqueViolation(e, "ux_company_fiscal_code"))
        {
            throw new ValidationException([$"Există deja o firmă activă cu codul fiscal {company.FiscalCode}."]);
        }
    }

    public async Task SetMarkedDeletedAsync(Guid id, bool marked, CancellationToken ct = default)
    {
        session.Demand(Permissions.EditCompanies);
        var user = session.RequireUser();
        try
        {
            await db.InTransactionAsync(async (c, tx) =>
            {
                await Access.EnsureCompanyAsync(session, c, tx, id);
                await c.ExecuteAsync("""
                    update core.company set is_marked_deleted=@marked, updated_at=now(), updated_by=@uid, row_version=row_version+1
                     where id=@id
                    """, new { id, marked, uid = user.Id }, tx);
                await Audit.WriteAsync(c, tx, user.Id, id, marked ? "mark_delete" : "unmark_delete", "company", id.ToString(),
                    null, new { is_marked_deleted = marked }, session.ClientInfo);
            }, ct);
        }
        catch (PostgresException e) when (Access.IsUniqueViolation(e, "ux_company_fiscal_code"))
        {
            throw new ValidationException(["Nu se poate restabili: există deja o firmă activă cu același cod fiscal."]);
        }
    }
}

internal static class DynamicParametersExtensions
{
    public static DynamicParameters Also(this DynamicParameters p, Action<DynamicParameters> a) { a(p); return p; }
}
