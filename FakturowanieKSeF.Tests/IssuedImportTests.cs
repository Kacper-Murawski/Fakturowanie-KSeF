using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using FakturowanieKSeF.Api.Data;
using FakturowanieKSeF.Api.Services;
using FakturowanieKSeF.Contracts.Calculation;
using FakturowanieKSeF.Contracts.Dtos;
using FakturowanieKSeF.Ksef;
using FakturowanieKSeF.Ksef.Fa3;
using FakturowanieKSeF.Models;
using FakturowanieKSeF.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FakturowanieKSeF.Tests;

/// <summary>Import faktur sprzedażowych wystawionych poza aplikacją (D44): dane z XML, deduplikacja, korekty, izolacja.</summary>
public class IssuedImportTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static readonly Address BuyerAddress = new() { Street = "ul. Handlowa 10", PostalCode = "30-001", City = "Kraków", CountryCode = "PL" };

    private async Task<(HttpClient Client, string Nip)> CompanyAsync()
    {
        var nip = TestUsers.RandomNip();
        var client = await factory.CreateClientWithCompanyAsync(nip);
        (await client.PostAsync("/api/company/ksef/test-token", null)).EnsureSuccessStatusCode();
        return (client, nip);
    }

    /// <summary>Faktura wystawiona „w innym programie” przez firmę (sprzedawca = NIP firmy) i trwale zapisana w KSeF.</summary>
    private string PublishExternal(string sellerNip, string number, decimal price, string? correctedKsef = null, string kind = "VAT")
    {
        var line = InvoiceCalculator.CalculateLine(new LineInput(2, price, VatRate.Rate23));
        var invoice = new Invoice
        {
            Number = number, IssueDate = new DateOnly(2026, 11, 2), Currency = "PLN", PaymentMethod = PaymentMethod.Transfer,
            DueDate = new DateOnly(2026, 11, 16), BankAccountNumber = "61109010140000071219812874",
            Seller = new InvoiceParty { Name = "Moja Firma sp. z o.o.", Nip = sellerNip, Address = BuyerAddress },
            Buyer = new InvoiceParty { Name = "Klient z innego programu S.A.", Nip = "1234563218", Address = BuyerAddress },
            Items = [new InvoiceItem { Position = 1, Name = "Serwis", Unit = "szt.", Quantity = 2, UnitNetPrice = price, VatRate = VatRate.Rate23,
                NetAmount = line.NetAmount, VatAmount = line.VatAmount, GrossAmount = line.GrossAmount }]
        };
        if (correctedKsef is not null)
        {
            var before = InvoiceCalculator.CalculateLine(new LineInput(2, 100m, VatRate.Rate23));
            invoice.Kind = InvoiceKind.Correction;
            invoice.CorrectionReason = "Rabat";
            invoice.CorrectedInvoiceNumber = "INNY/1/2026";
            invoice.CorrectedInvoiceIssueDate = new DateOnly(2026, 11, 2);
            invoice.CorrectedInvoiceKsefNumber = correctedKsef;
            invoice.Items.Insert(0, new InvoiceItem { Position = 0, BeforeCorrection = true, Name = "Serwis", Unit = "szt.", Quantity = 2,
                UnitNetPrice = 100m, VatRate = VatRate.Rate23, NetAmount = before.NetAmount, VatAmount = before.VatAmount, GrossAmount = before.GrossAmount });
        }
        var xml = new Fa3XmlGenerator().Generate(invoice);
        if (kind != "VAT") xml = xml.Replace("<RodzajFaktury>VAT</RodzajFaktury>", $"<RodzajFaktury>{kind}</RodzajFaktury>");

        var stored = factory.Time.GetUtcNow().AddMinutes(-30);
        var ksefNumber = $"{sellerNip}-20261102-{Random.Shared.NextInt64(0, 0xFFFFFFFFFFFF):X12}-00";
        var meta = new KsefInvoiceMetadata(ksefNumber, number, new DateOnly(2026, 11, 2), stored, stored, sellerNip, "Moja Firma",
            0, 0, 0, "PLN", Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(xml))));
        lock (factory.Ksef.Received)
        {
            if (!factory.Ksef.Issued.TryGetValue(sellerNip, out var list)) factory.Ksef.Issued[sellerNip] = list = [];
            list.Add((meta, xml));
        }
        return ksefNumber;
    }

    private async Task<SyncResultDto> ImportAsync(string nip)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var company = await db.Companies.SingleAsync(c => c.Nip == nip);
        return await scope.ServiceProvider.GetRequiredService<IssuedInvoiceImport>().SyncAsync(company);
    }

    [Fact]
    public async Task FakturaZInnegoProgramu_JestImportowana_ZDanymiZXml_IBezDuplikatow()
    {
        var (client, nip) = await CompanyAsync();
        var ksef = PublishExternal(nip, "INNY/1/2026", 100m);

        var result = await ImportAsync(nip);
        Assert.Equal(1, result.Downloaded);

        var list = (await client.GetFromJsonAsync<PagedResult<InvoiceListItemDto>>("/api/invoices"))!;
        var item = Assert.Single(list.Items);
        Assert.Equal(InvoiceOrigin.KsefImport, item.Origin);
        Assert.Equal(InvoiceStatus.Accepted, item.Status);
        Assert.Equal(PaymentStatus.Unpaid, item.PaymentStatus);

        var invoice = (await client.GetFromJsonAsync<InvoiceDto>($"/api/invoices/{item.Id}"))!;
        Assert.Equal("INNY/1/2026", invoice.Number);
        Assert.Equal(ksef, invoice.KsefNumber);
        Assert.Equal(246m, invoice.TotalGross);
        Assert.Equal("Klient z innego programu S.A.", invoice.Buyer.Name);
        Assert.Equal(("30-001", "Kraków"), (invoice.Buyer.Address.PostalCode, invoice.Buyer.Address.City));
        Assert.Equal(new DateOnly(2026, 11, 16), invoice.DueDate);
        Assert.Equal("Serwis", Assert.Single(invoice.Items).Name);

        // XML i PDF to dokument z KSeF; faktura tylko do odczytu, ale z rozliczeniem
        Assert.Contains("INNY/1/2026", await client.GetStringAsync($"/api/invoices/{invoice.Id}/xml"));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/invoices/{invoice.Id}/pdf")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.DeleteAsync($"/api/invoices/{invoice.Id}")).StatusCode);
        (await client.PostAsJsonAsync($"/api/invoices/{invoice.Id}/payments",
            new AddPaymentRequest { PaidOn = new DateOnly(2026, 11, 3), Amount = 246m })).EnsureSuccessStatusCode();

        // Ponowny import (np. od początku okresu) - bez duplikatu; usługa wysyłki nie pyta o UPO
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Companies.Where(c => c.Nip == nip).ExecuteUpdateAsync(u => u.SetProperty(c => c.IssuedInvoicesSyncedUntil, (DateTime?)null));
        }
        Assert.Equal(0, (await ImportAsync(nip)).Downloaded);
        Assert.Equal(1, (await client.GetFromJsonAsync<PagedResult<InvoiceListItemDto>>("/api/invoices"))!.TotalCount);
        Assert.Equal(0, await factory.ProcessKsefAsync());
    }

    [Fact]
    public async Task FakturaWyslanaZAplikacji_NieJestImportowanaPonownie_ATenSamNumerZInnegoProgramuJestDozwolony()
    {
        var (client, nip) = await CompanyAsync();
        var own = await factory.AcceptedInvoiceAsync(client);

        // KSeF zwraca też fakturę wysłaną przez aplikację (ten sam XML)
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var submission = await db.KsefSubmissions.SingleAsync(s => s.InvoiceId == own.Id);
            var stored = factory.Time.GetUtcNow().AddMinutes(-20);
            factory.Ksef.Issued[nip] =
            [
                (new KsefInvoiceMetadata(own.KsefNumber!, own.Number, own.IssueDate, stored, stored, nip, "Moja Firma", 0, 0, 0, "PLN",
                    submission.InvoiceHash), submission.SentXml)
            ];
        }
        PublishExternal(nip, own.Number, 50m); // inny program użył tego samego numeru

        var result = await ImportAsync(nip);

        Assert.Equal(1, result.Downloaded);
        var all = (await client.GetFromJsonAsync<PagedResult<InvoiceListItemDto>>("/api/invoices"))!.Items;
        Assert.Equal(2, all.Count);
        Assert.Equal(2, all.Count(i => i.Number == own.Number));
    }

    [Fact]
    public async Task KorektaZInnegoProgramu_ZmieniaNaleznoscZaimportowanejFaktury_INieobslugiwanyRodzajJestPomijany()
    {
        var (client, nip) = await CompanyAsync();
        var original = PublishExternal(nip, "INNY/1/2026", 100m);
        PublishExternal(nip, "INNY/KOR/1/2026", 80m, correctedKsef: original);
        PublishExternal(nip, "INNY/ZAL/1/2026", 10m, kind: "ZAL");

        var result = await ImportAsync(nip);

        Assert.Equal(2, result.Downloaded);
        Assert.Equal(1, result.Skipped);
        var vat = (await client.GetFromJsonAsync<PagedResult<InvoiceListItemDto>>("/api/invoices?q=INNY/1/2026"))!.Items.Single(i => i.Kind == InvoiceKind.Vat);
        var details = (await client.GetFromJsonAsync<InvoiceDto>($"/api/invoices/{vat.Id}"))!;
        Assert.Single(details.Corrections!);
        Assert.Equal(196.80m, details.Payment!.TotalDue); // 246,00 - 49,20
    }

    /// <summary>Dokument z innego programu (dowolny XML) opublikowany w atrapie KSeF jako faktura wystawiona przez firmę.</summary>
    private string PublishXml(string sellerNip, string number, string xml)
    {
        var stored = factory.Time.GetUtcNow().AddMinutes(-30);
        var ksefNumber = $"{sellerNip}-20261102-{Random.Shared.NextInt64(0, 0xFFFFFFFFFFFF):X12}-00";
        var meta = new KsefInvoiceMetadata(ksefNumber, number, new DateOnly(2026, 11, 2), stored, stored, sellerNip, "Moja Firma",
            0, 0, 0, "PLN", Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(xml))));
        lock (factory.Ksef.Received)
        {
            if (!factory.Ksef.Issued.TryGetValue(sellerNip, out var list)) factory.Ksef.Issued[sellerNip] = list = [];
            list.Add((meta, xml));
        }
        return ksefNumber;
    }

    /// <summary>Faktura 2 szt. × 100 zł (23%) wystawiona w innym programie; <paramref name="edit"/> zmienia jej XML.</summary>
    private static string ExternalXml(string sellerNip, string number, Action<System.Xml.Linq.XDocument, System.Xml.Linq.XNamespace> edit)
    {
        var line = InvoiceCalculator.CalculateLine(new LineInput(2, 100m, VatRate.Rate23));
        var xml = new Fa3XmlGenerator().Generate(new Invoice
        {
            Number = number, IssueDate = new DateOnly(2026, 11, 2), Currency = "PLN", PaymentMethod = PaymentMethod.Transfer,
            DueDate = new DateOnly(2026, 11, 16), BankAccountNumber = "61109010140000071219812874",
            Seller = new InvoiceParty { Name = "Moja Firma sp. z o.o.", Nip = sellerNip, Address = BuyerAddress },
            Buyer = new InvoiceParty { Name = "Klient z innego programu S.A.", Nip = "1234563218", Address = BuyerAddress },
            Items = [new InvoiceItem { Position = 1, Name = "Serwis", Unit = "szt.", Quantity = 2, UnitNetPrice = 100m, VatRate = VatRate.Rate23,
                NetAmount = line.NetAmount, VatAmount = line.VatAmount, GrossAmount = line.GrossAmount }]
        });
        var doc = System.Xml.Linq.XDocument.Parse(xml);
        edit(doc, Fa3XmlGenerator.Namespace);
        return doc.ToString(System.Xml.Linq.SaveOptions.DisableFormatting);
    }

    [Fact]
    public async Task KorektaFakturyImportowanejZRabatem_RoznicaZgodnaZDokumentem()
    {
        // Faktura z innego programu z rabatem w wierszu (P_10 = 20): netto 180,00, VAT 41,40, brutto 221,40 (FAK-1)
        var (client, nip) = await CompanyAsync();
        PublishXml(nip, "RABAT/1/2026", ExternalXml(nip, "RABAT/1/2026", (doc, ns) =>
        {
            var row = doc.Descendants(ns + "FaWiersz").Single();
            row.Element(ns + "P_11")!.AddBeforeSelf(new System.Xml.Linq.XElement(ns + "P_10", "20.00"));
            row.Element(ns + "P_11")!.Value = "180.00";
            doc.Descendants(ns + "P_13_1").Single().Value = "180.00";
            doc.Descendants(ns + "P_14_1").Single().Value = "41.40";
            doc.Descendants(ns + "P_15").Single().Value = "221.40";
        }));
        (await client.PostAsync("/api/invoices/import-from-ksef", null)).EnsureSuccessStatusCode();
        var imported = (await client.GetFromJsonAsync<PagedResult<InvoiceListItemDto>>("/api/invoices?q=RABAT/1/2026"))!.Items.Single();

        var state = (await client.GetFromJsonAsync<CorrectionStateDto>($"/api/invoices/{imported.Id}/correction-state"))!;
        Assert.Null(state.NotCorrectable);
        Assert.Equal(180.00m, state.Items.Single().NetAmount); // kwota z dokumentu, nie 2 × 100

        // Korekta do 1 szt. × 90 zł: różnica -90,00 netto / -20,70 VAT / -110,70 brutto (wcześniej -110 / -25,30 / -135,30)
        var correction = await client.PostAsJsonAsync("/api/invoices", new SaveInvoiceRequest
        {
            CorrectedInvoiceId = imported.Id, CorrectionReason = "Zwrot części towaru", CorrectionType = CorrectionType.CorrectionDate,
            IssueDate = new DateOnly(2026, 11, 10), PaymentMethod = PaymentMethod.Transfer,
            Items = [new SaveInvoiceItemRequest { Name = "Serwis", Unit = "szt.", Quantity = 1, UnitNetPrice = 90m, VatRate = VatRate.Rate23 }]
        });
        Assert.Equal(HttpStatusCode.Created, correction.StatusCode);
        var dto = (await correction.Content.ReadFromJsonAsync<InvoiceDto>())!;
        Assert.Equal((-90.00m, -20.70m, -110.70m), (dto.TotalNet, dto.TotalVat, dto.TotalGross));

        var xml = System.Xml.Linq.XDocument.Parse(await client.GetStringAsync($"/api/invoices/{dto.Id}/xml"));
        System.Xml.Linq.XNamespace ns = Fa3XmlGenerator.Namespace;
        Assert.Equal("-90.00", xml.Descendants(ns + "P_13_1").Single().Value);
        Assert.Equal("-20.70", xml.Descendants(ns + "P_14_1").Single().Value);
        Assert.Equal("-110.70", xml.Descendants(ns + "P_15").Single().Value);
        var beforeRow = xml.Descendants(ns + "FaWiersz").Single(w => w.Element(ns + "StanPrzed") is not null);
        Assert.Equal("180.00", beforeRow.Element(ns + "P_11")!.Value); // stan przed jak na dokumencie
    }

    [Fact]
    public async Task FakturaImportowanaZCenamiBrutto_NieMozeBycKorygowanaWAplikacji()
    {
        // Pozycje z cenami brutto (P_9B/P_11A zamiast P_9A/P_11) - aplikacja nie odtworzy kwot (FAK-1, D59)
        var (client, nip) = await CompanyAsync();
        PublishXml(nip, "BRUTTO/1/2026", ExternalXml(nip, "BRUTTO/1/2026", (doc, ns) =>
        {
            var row = doc.Descendants(ns + "FaWiersz").Single();
            row.Element(ns + "P_9A")!.Name = ns + "P_9B";
            row.Element(ns + "P_9B")!.Value = "123.00";
            row.Element(ns + "P_11")!.Name = ns + "P_11A";
            row.Element(ns + "P_11A")!.Value = "246.00";
        }));
        (await client.PostAsync("/api/invoices/import-from-ksef", null)).EnsureSuccessStatusCode();
        var imported = (await client.GetFromJsonAsync<PagedResult<InvoiceListItemDto>>("/api/invoices?q=BRUTTO/1/2026"))!.Items.Single();

        var state = (await client.GetFromJsonAsync<CorrectionStateDto>($"/api/invoices/{imported.Id}/correction-state"))!;
        Assert.Contains("nie da się odtworzyć", state.NotCorrectable);
        var correction = await client.PostAsJsonAsync("/api/invoices", new SaveInvoiceRequest
        {
            CorrectedInvoiceId = imported.Id, CorrectionReason = "Zwrot", CorrectionType = CorrectionType.CorrectionDate,
            IssueDate = new DateOnly(2026, 11, 10), PaymentMethod = PaymentMethod.Transfer,
            Items = [new SaveInvoiceItemRequest { Name = "Serwis", Unit = "szt.", Quantity = 1, UnitNetPrice = 90m, VatRate = VatRate.Rate23 }]
        });
        Assert.Equal(HttpStatusCode.Conflict, correction.StatusCode);
    }

    [Fact]
    public async Task DwieFirmyOTymSamymNip_ImportujaTeSameFakturyNiezaleznie()
    {
        // Np. właściciel i biuro rachunkowe na osobnych kontach (D56) - numer KSeF unikalny tylko w obrębie firmy (ISO-1)
        var nip = TestUsers.RandomNip();
        var clientA = await factory.CreateClientWithCompanyAsync(nip);
        var clientB = await factory.CreateClientWithCompanyAsync(nip);
        foreach (var c in new[] { clientA, clientB })
            (await c.PostAsync("/api/company/ksef/test-token", null)).EnsureSuccessStatusCode();
        var ksefNumber = PublishExternal(nip, "WSPOLNA/1/2026", 100m);

        foreach (var c in new[] { clientA, clientB })
        {
            var result = await c.PostAsync("/api/invoices/import-from-ksef", null);
            Assert.Equal(HttpStatusCode.OK, result.StatusCode);
            Assert.Equal(1, (await result.Content.ReadFromJsonAsync<SyncResultDto>())!.Downloaded);
            var list = (await c.GetFromJsonAsync<PagedResult<InvoiceListItemDto>>("/api/invoices"))!;
            Assert.Equal(ksefNumber, (await c.GetFromJsonAsync<InvoiceDto>($"/api/invoices/{list.Items.Single().Id}"))!.KsefNumber);
        }
    }

    [Fact]
    public async Task RecznyImport_WymagaTokenu_JestOgraniczonyCzasowo_IDotyczyTylkoWlasnejFirmy()
    {
        var noToken = await factory.CreateClientWithCompanyAsync(TestUsers.RandomNip());
        Assert.Equal(HttpStatusCode.Conflict, (await noToken.PostAsync("/api/invoices/import-from-ksef", null)).StatusCode);

        var (clientA, nipA) = await CompanyAsync();
        PublishExternal(nipA, "A/1/2026", 100m);
        var (clientB, _) = await CompanyAsync();

        var first = await clientA.PostAsync("/api/invoices/import-from-ksef", null);
        Assert.Equal(1, (await first.Content.ReadFromJsonAsync<SyncResultDto>())!.Downloaded);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await clientA.PostAsync("/api/invoices/import-from-ksef", null)).StatusCode);

        (await clientB.PostAsync("/api/invoices/import-from-ksef", null)).EnsureSuccessStatusCode();
        Assert.Equal(0, (await clientB.GetFromJsonAsync<PagedResult<InvoiceListItemDto>>("/api/invoices"))!.TotalCount);
    }
}
