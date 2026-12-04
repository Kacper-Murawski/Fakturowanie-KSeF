using System.Net.Http.Json;
using FakturowanieKSeF.Api.Data;
using FakturowanieKSeF.Api.Services;
using FakturowanieKSeF.Api.Services.Email;
using FakturowanieKSeF.Contracts.Dtos;
using FakturowanieKSeF.Ksef;
using FakturowanieKSeF.Models;
using FakturowanieKSeF.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace FakturowanieKSeF.Tests;

/// <summary>
/// Izolacja błędów w usługach w tle (ISO-2, KSEF-6, D57): błąd jednej firmy, harmonogramu lub faktury nie zatrzymuje
/// obsługi pozostałych. Osobna instancja aplikacji - testy przesuwają zegar i psują dane wybranych firm.
/// </summary>
public class BackgroundIsolationTests(BackgroundIsolationTests.IsolationFactory factory) : IClassFixture<BackgroundIsolationTests.IsolationFactory>
{
    public sealed class IsolationFactory : ApiFactory;

    private async Task<T> InScopeAsync<T>(Func<IServiceProvider, Task<T>> action)
    {
        using var scope = factory.Services.CreateScope();
        return await action(scope.ServiceProvider);
    }

    private async Task<int> CompanyIdAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<List<AccessibleCompanyDto>>("/api/account/companies"))!.Single().Id;

    [Fact]
    public async Task FakturyCykliczne_BladJednegoHarmonogramu_NieWstrzymujeInnych_APo3DniachWstrzymanie()
    {
        // Firma A: wzór w EUR - utworzenie szkicu wymaga kursu NBP; firma B: wzór w PLN
        var clientA = await factory.CreateClientWithKsefAsync();
        var eur = TestUsers.SampleInvoice();
        eur.Currency = "EUR";
        var templateA = await factory.AcceptedInvoiceAsync(clientA, eur);
        var clientB = await factory.CreateClientWithKsefAsync();
        var templateB = await factory.AcceptedInvoiceAsync(clientB);

        async Task<RecurringInvoiceDto> ScheduleAsync(HttpClient c, int templateId) =>
            (await (await c.PostAsJsonAsync("/api/recurring-invoices", new SaveRecurringInvoiceRequest
            {
                TemplateInvoiceId = templateId, IntervalMonths = 1, NextIssueDate = factory.Time.Today, Name = "Abonament"
            })).Content.ReadFromJsonAsync<RecurringInvoiceDto>())!;
        var scheduleA = await ScheduleAsync(clientA, templateA.Id);
        var scheduleB = await ScheduleAsync(clientB, templateB.Id);

        Task RunAsync() => InScopeAsync(s => s.GetRequiredService<RecurringInvoices>().RunAsync());
        Task<RecurringInvoice> LoadAsync(int id) =>
            InScopeAsync(s => s.GetRequiredService<AppDbContext>().RecurringInvoices.AsNoTracking().SingleAsync(r => r.Id == id));

        // Nieoczekiwany błąd przy szkicu A (nie błąd wzoru) - B dostaje swój szkic, A próbuje ponownie
        factory.Nbp.Failure = new InvalidOperationException("Nieoczekiwany błąd");
        try
        {
            await RunAsync();
            await RunAsync(); // drugi przebieg tego samego dnia nie zwiększa licznika dni
            var a1 = await LoadAsync(scheduleA.Id);
            Assert.True(a1.IsActive);
            Assert.Equal(1, a1.FailedDays);
            Assert.Contains("spróbuje ponownie", a1.LastError);
            Assert.Equal(1, (await LoadAsync(scheduleB.Id)).IssuedCount);

            factory.Time.Advance(TimeSpan.FromDays(1));
            await RunAsync();
            Assert.True((await LoadAsync(scheduleA.Id)).IsActive);

            factory.Time.Advance(TimeSpan.FromDays(1));
            await RunAsync();
            var a3 = await LoadAsync(scheduleA.Id);
            Assert.False(a3.IsActive); // trzeci dzień błędów z rzędu - wstrzymany z opisem
            Assert.Equal(3, a3.FailedDays);
            Assert.Contains("wstrzymany", a3.LastError);
            Assert.Equal(0, a3.IssuedCount);
        }
        finally
        {
            factory.Nbp.Failure = null;
        }
    }

    [Fact]
    public async Task Przypomnienia_BladJednejFirmy_NieZatrzymujePrzypomnienInnych()
    {
        async Task<(int CompanyId, InvoiceDto Invoice)> OverdueAsync()
        {
            var client = await factory.CreateClientWithKsefAsync();
            var customerRequest = TestUsers.SampleCustomer(nip: TestUsers.RandomNip());
            customerRequest.Email = $"platnosci_{Guid.NewGuid():N}@kontrahent.example";
            var customer = (await (await client.PostAsJsonAsync("/api/customers", customerRequest)).Content.ReadFromJsonAsync<CustomerDto>())!;
            var request = TestUsers.SampleInvoice(customer.Id);
            request.IssueDate = new DateOnly(2026, 9, 1);
            request.DueDate = new DateOnly(2026, 9, 15);
            var invoice = await factory.AcceptedInvoiceAsync(client, request);
            (await client.PutAsJsonAsync("/api/company/notifications",
                new SaveNotificationSettingsRequest { AutoReminders = true, ReminderDaysAfterDue = 3 })).EnsureSuccessStatusCode();
            return (await CompanyIdAsync(client), invoice);
        }

        var (companyA, _) = await OverdueAsync();
        var (_, invoiceB) = await OverdueAsync();
        // Dane firmy A powodują wyjątek przy obsłudze (liczba dni spoza zakresu dat)
        await InScopeAsync(s => s.GetRequiredService<AppDbContext>().Companies.Where(c => c.Id == companyA)
            .ExecuteUpdateAsync(u => u.SetProperty(c => c.ReminderDaysAfterDue, int.MaxValue)));

        await InScopeAsync(s => s.GetRequiredService<PaymentReminders>().RunAutomaticAsync());

        var reminders = await InScopeAsync(s => s.GetRequiredService<AppDbContext>().EmailMessages
            .CountAsync(m => m.InvoiceId == invoiceB.Id && m.Kind == EmailKind.PaymentReminder));
        Assert.Equal(1, reminders);
    }

    [Fact]
    public async Task SynchronizacjaCykliczna_BladJednejFirmy_NiePrzerywaSynchronizacjiPozostalych()
    {
        var nipA = TestUsers.RandomNip();
        var clientA = await factory.CreateClientWithCompanyAsync(nipA);
        (await clientA.PostAsync("/api/company/ksef/test-token", null)).EnsureSuccessStatusCode();
        var companyA = await CompanyIdAsync(clientA);
        var nipB = TestUsers.RandomNip();
        var clientB = await factory.CreateClientWithCompanyAsync(nipB);
        (await clientB.PostAsync("/api/company/ksef/test-token", null)).EnsureSuccessStatusCode();
        var companyB = await CompanyIdAsync(clientB);

        // Token firmy A nieczytelny (np. utracony klucz szyfrujący) - odszyfrowanie rzuca wyjątek
        await InScopeAsync(s => s.GetRequiredService<AppDbContext>().Companies.Where(c => c.Id == companyA)
            .ExecuteUpdateAsync(u => u.SetProperty(c => c.KsefTokenEncrypted, "uszkodzony-token")));
        var stored = factory.Time.GetUtcNow().AddHours(-1);
        var number = $"1234563218-20261110-{Random.Shared.NextInt64(0, 0xFFFFFFFFFFFF):X12}-00";
        lock (factory.Ksef.Received)
        {
            if (!factory.Ksef.Received.TryGetValue(nipB, out var list)) factory.Ksef.Received[nipB] = list = [];
            list.Add((new KsefInvoiceMetadata(number, "FV/9/11/2026", new DateOnly(2026, 11, 9), stored, stored, "1234563218",
                "Hurtownia Dostawca sp. z o.o.", 115m, 19.25m, 134.25m, "PLN"),
                ReceivedInvoicesTests.ForeignInvoiceXml("1234563218", nipB, "FV/9/11/2026", 3)));
        }

        var worker = factory.Services.GetServices<IHostedService>().OfType<ReceivedInvoicesWorker>().Single();
        await worker.RunCycleAsync();

        var (a, bInvoices) = await InScopeAsync(async s =>
        {
            var db = s.GetRequiredService<AppDbContext>();
            return (await db.Companies.AsNoTracking().SingleAsync(c => c.Id == companyA),
                await db.ReceivedInvoices.CountAsync(r => r.CompanyId == companyB));
        });
        Assert.Equal(1, bInvoices);
        Assert.NotNull(a.ReceivedInvoicesLastSyncError); // błąd zapisany przy firmie A
        Assert.Equal(factory.Time.UtcDateTime, a.ReceivedInvoicesLastSyncAt); // kolejna próba po zwykłym odstępie
    }

    [Fact]
    public async Task RownoleglaSynchronizacja_TaSamaFaktura_BezBleduIBezDuplikatu()
    {
        var nip = TestUsers.RandomNip();
        var client = await factory.CreateClientWithCompanyAsync(nip);
        (await client.PostAsync("/api/company/ksef/test-token", null)).EnsureSuccessStatusCode();
        var companyId = await CompanyIdAsync(client);
        var stored = factory.Time.GetUtcNow().AddHours(-1);
        var number = $"1234563218-20261110-{Random.Shared.NextInt64(0, 0xFFFFFFFFFFFF):X12}-00";
        lock (factory.Ksef.Received)
        {
            if (!factory.Ksef.Received.TryGetValue(nip, out var list)) factory.Ksef.Received[nip] = list = [];
            list.Add((new KsefInvoiceMetadata(number, "FV/8/11/2026", new DateOnly(2026, 11, 9), stored, stored, "1234563218",
                "Hurtownia Dostawca sp. z o.o.", 115m, 19.25m, 134.25m, "PLN"),
                ReceivedInvoicesTests.ForeignInvoiceXml("1234563218", nip, "FV/8/11/2026", 3)));
        }

        // Druga synchronizacja (np. ręczna obok cyklicznej) zapisuje tę samą fakturę w trakcie pobierania
        factory.Ksef.OnDownload = (_, ksefNumber) =>
        {
            if (ksefNumber != number) return;
            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.ReceivedInvoices.Add(new ReceivedInvoice
            {
                CompanyId = companyId, KsefNumber = number, InvoiceNumber = "FV/8/11/2026", SellerNip = "1234563218",
                SellerName = "Hurtownia Dostawca sp. z o.o.", IssueDate = new DateOnly(2026, 11, 9), Currency = "PLN",
                TotalNet = 115m, TotalVat = 19.25m, TotalGross = 134.25m, KsefAcceptedAt = stored.UtcDateTime,
                Xml = "<x/>", DownloadedAt = factory.Time.UtcDateTime
            });
            db.SaveChanges();
        };
        try
        {
            var company = await InScopeAsync(s => s.GetRequiredService<AppDbContext>().Companies.AsNoTracking().SingleAsync(c => c.Id == companyId));
            var result = await InScopeAsync(async s =>
            {
                var db = s.GetRequiredService<AppDbContext>();
                var tracked = await db.Companies.SingleAsync(c => c.Id == companyId);
                return await s.GetRequiredService<ReceivedInvoiceSync>().SyncAsync(tracked);
            });

            Assert.True(result.Complete);
            var after = await InScopeAsync(async s =>
            {
                var db = s.GetRequiredService<AppDbContext>();
                return (Count: await db.ReceivedInvoices.CountAsync(r => r.CompanyId == companyId && r.KsefNumber == number),
                    Company: await db.Companies.AsNoTracking().SingleAsync(c => c.Id == companyId));
            });
            Assert.Equal(1, after.Count);
            Assert.Null(after.Company.ReceivedInvoicesLastSyncError);
            Assert.NotNull(after.Company.ReceivedInvoicesSyncedUntil); // punkt kontrolny przesunięty mimo kolizji
        }
        finally
        {
            factory.Ksef.OnDownload = null;
        }
    }

    [Fact]
    public async Task Numeracja_RecznyNumerZBardzoDuzaLiczba_NiePsujeKolejnego()
    {
        var client = await factory.CreateClientWithCompanyAsync(TestUsers.RandomNip());
        var manual = TestUsers.SampleInvoice();
        manual.Number = "FV/2147483647/11/2026";
        (await client.PostAsJsonAsync("/api/invoices", manual)).EnsureSuccessStatusCode();

        // Wcześniej: przepełnienie int → „FV/-2147483648/11/2026” i trwała kolizja numerów (ISO-2)
        var next = await client.GetFromJsonAsync<Dictionary<string, string>>("/api/invoices/next-number?issueDate=2026-11-10");
        Assert.Equal("FV/1/11/2026", next!["number"]);
        var auto = await (await client.PostAsJsonAsync("/api/invoices", TestUsers.SampleInvoice())).Content.ReadFromJsonAsync<InvoiceDto>();
        Assert.Equal("FV/1/11/2026", auto!.Number);
    }
}
