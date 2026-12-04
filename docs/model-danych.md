# Model danych

Baza PostgreSQL 16, mapowanie EF Core 10 (code-first, migracje w `FakturowanieKSeF.Api/Data/Migrations`).
Encje: `FakturowanieKSeF.Models`, konfiguracja relacji i indeksów: `FakturowanieKSeF.Api/Data/AppDbContext.cs`.

## Diagram ERD

Tabele ASP.NET Core Identity poza `AspNetUsers` (role, claimy, loginy zewnętrzne, tokeny) pominięto.
Kolumny typów własnych (adres, strony faktury) są w tabeli właściciela z prefiksem, np. `Buyer_Address_City`.

```mermaid
erDiagram
    AspNetUsers ||--o| Companies : "posiada (1 konto = 1 firma)"
    Companies ||--o{ Customers : "książka adresowa"
    Companies ||--o{ CompanyMembers : "użytkownicy z rolą (D46)"
    AspNetUsers ||--o{ CompanyMembers : "dostęp do firm"
    Companies ||--o{ CompanyInvitations : "zaproszenia"
    Companies ||--o{ Products : "katalog towarów i usług"
    Companies ||--o{ Invoices : "wystawia"
    Companies ||--o{ ReceivedInvoices : "otrzymuje z KSeF"
    Customers |o--o{ Invoices : "źródło danych nabywcy"
    Invoices ||--|{ InvoiceItems : "pozycje"
    Invoices ||--o{ KsefSubmissions : "próby wysyłki"
    Invoices |o--o{ Invoices : "korekty (CorrectedInvoiceId)"
    Invoices |o--o| Invoices : "faktura VAT z proformy (ProformaId)"
    Invoices |o--o{ Payments : "wpłaty nabywcy"
    ReceivedInvoices |o--o{ Payments : "zapłaty sprzedawcy"
    Companies ||--o{ Payments : "rozliczenia"
    Companies ||--o{ EmailMessages : "kolejka e-mail"
    Companies ||--o{ RecurringInvoices : "faktury cykliczne"
    Invoices ||--o{ RecurringInvoices : "wzór"
    Invoices |o--o{ EmailMessages : "załączniki (PDF, XML)"

    AspNetUsers {
        string Id PK
        string Email
        string PasswordHash
        string FirstName "opcjonalne"
        string LastName "opcjonalne"
        timestamptz RegistrationDate
    }

    Companies {
        int Id PK
        string OwnerId FK "unikalny"
        string Name
        string Nip "10 cyfr"
        string Address_Street
        string Address_PostalCode
        string Address_City
        string Address_CountryCode "ISO, np. PL"
        string Email
        string Phone
        string BankAccountNumber
        text KsefTokenEncrypted "tylko zaszyfrowany"
        timestamptz KsefTokenUpdatedAt
        timestamptz ReceivedInvoicesSyncedUntil "punkt kontrolny (HWM)"
        timestamptz ReceivedInvoicesLastSyncAt
        string ReceivedInvoicesLastSyncError
        timestamptz CreatedAt
        timestamptz UpdatedAt
        bool IsDeleted
        timestamptz IssuedInvoicesSyncedUntil "HWM importu sprzedaży (D44)"
        bool AutoRemindersEnabled "automatyczne przypomnienia (D37)"
        int ReminderDaysAfterDue "dni po terminie"
        bool NotifyReceivedInvoices "powiadomienia o fakturach kosztowych (D38)"
        string NotificationEmail "puste - adres konta"
    }

    Customers {
        int Id PK
        int CompanyId FK
        string Name
        string Nip "null dla B2C"
        bool IsCompany
        string Address_Street
        string Address_PostalCode
        string Address_City
        string Address_CountryCode
        string Email
        timestamptz CreatedAt
        timestamptz UpdatedAt
        bool IsDeleted
    }

    Invoices {
        int Id PK
        int CompanyId FK
        int CustomerId FK "opcjonalny"
        string Number "unikalny w firmie, P_2"
        date IssueDate "P_1"
        string IssuePlace "P_1M"
        date SaleDate "P_6"
        string Currency "ISO 4217"
        numeric ExchangeRate "kurs NBP - waluta obca (D43)"
        date ExchangeRateDate
        string ExchangeRateTable "np. 216/A/NBP/2026"
        string PaymentMethod "FormaPlatnosci"
        date DueDate
        date PaidOn "Zaplacono/DataZaplaty - zapłacona przy wystawieniu"
        string BankAccountNumber "NrRB"
        string ExemptionBasis "P_19A - podstawa zwolnienia"
        string Seller_Name "kopia - Podmiot1"
        string Seller_Nip
        string Seller_Address_x "4 kolumny"
        string Buyer_Name "kopia - Podmiot2"
        string Buyer_Nip
        string Buyer_Address_x "4 kolumny"
        numeric TotalNet "18,2"
        numeric TotalVat "18,2"
        numeric TotalGross "18,2 - P_15"
        string Status "Draft/Pending/Accepted/Rejected"
        string Kind "Vat/Correction - RodzajFaktury"
        int CorrectedInvoiceId FK "faktura korygowana"
        string CorrectedInvoiceNumber "kopia - NrFaKorygowanej"
        date CorrectedInvoiceIssueDate "kopia"
        string CorrectedInvoiceKsefNumber "kopia - NrKSeFFaKorygowanej"
        string CorrectionReason "PrzyczynaKorekty"
        string CorrectionType "TypKorekty"
        string KsefNumber "unikalny w firmie"
        timestamptz KsefAcceptedAt
        xid xmin "współbieżność"
        timestamptz CreatedAt
        timestamptz UpdatedAt
        bool IsDeleted
        int ProformaId FK "proforma, z której wystawiono fakturę VAT (D42)"
        string Origin "App, KsefImport - pobrana z KSeF (D44)"
    }

    InvoiceItems {
        int Id PK
        int InvoiceId FK
        int Position "NrWierszaFa"
        string Name "P_7"
        string Unit "P_8A"
        numeric Quantity "22,6 - P_8B"
        numeric UnitNetPrice "22,8 - P_9A"
        string VatRate "P_12"
        numeric NetAmount "18,2 - P_11"
        numeric VatAmount "18,2"
        numeric GrossAmount "18,2"
        bool BeforeCorrection "StanPrzed - wiersz stanu przed korektą"
    }

    KsefSubmissions {
        int Id PK
        int InvoiceId FK
        timestamptz SentAt
        text SentXml "wysłany XML FA(3)"
        string InvoiceHash "SHA-256"
        string SessionReferenceNumber
        string InvoiceReferenceNumber
        int StatusCode "150/200/4xx"
        string StatusDescription
        text StatusDetails
        string KsefNumber
        timestamptz KsefAssignedAt
        text UpoXml
        timestamptz CompletedAt
        int FailedAttempts "błędy komunikacji"
        string LastError
        timestamptz NextAttemptAt "kolejny krok (brak - tylko ręcznie)"
        timestamptz LastAttemptAt
        timestamptz NeedsAttentionSince "wymaga wyjaśnienia"
    }

    ReceivedInvoices {
        int Id PK
        int CompanyId FK
        date DueDate "termin płatności z XML"
        string KsefNumber "unikalny w firmie"
        string InvoiceNumber
        string SellerNip
        string SellerName
        date IssueDate
        string Currency
        numeric TotalNet
        numeric TotalVat
        numeric TotalGross
        timestamptz KsefAcceptedAt
        string InvoiceHash "SHA-256 (do kodu QR)"
        text Xml "pełny XML z KSeF"
        timestamptz DownloadedAt
        bool BankAccountOnWhiteList "wynik sprawdzenia rachunku (null - nie sprawdzano)"
        date BankAccountCheckedOn "stan wykazu na dzień"
        string BankAccountCheckRequestId "identyfikator zapytania MF"
    }

    Products {
        int Id PK
        int CompanyId FK
        string Name "unikalna w firmie, kopiowana do P_7"
        string Unit "P_8A"
        numeric UnitNetPrice "P_9A, 22,8"
        string VatRate "P_12"
        bool IsDeleted
    }

    EmailMessages {
        int Id PK
        int CompanyId FK "brak - wiadomości systemowe konta"
        int InvoiceId FK "opcjonalnie - załączniki"
        string Kind "Invoice, PaymentReminder, ..., AccountConfirmation, PasswordReset, EmailChange"
        string To
        string Subject
        text Body "zwykły tekst"
        string Status "Pending, Sent, Failed"
        int Attempts
        timestamptz NextAttemptAt
        string LastError
        timestamptz CreatedAt
        timestamptz SentAt
    }

    RecurringInvoices {
        int Id PK
        int CompanyId FK
        int TemplateInvoiceId FK "faktura-wzór"
        string Name
        int IntervalMonths "1, 3, 6, 12"
        int DayOfMonth "dzień wystawienia"
        date NextIssueDate
        date EndDate
        bool IsActive
        bool NotifyByEmail
        int FailedDays "dni z błędem z rzędu (po 3 - wstrzymanie)"
        date LastFailedOn
        int IssuedCount
        date LastIssuedOn
        int LastInvoiceId
        string LastError
        bool IsDeleted
    }

    CompanyMembers {
        int Id PK
        int CompanyId FK
        string UserId FK
        string Role "Employee, Accountant (właściciel: Companies.OwnerId)"
        timestamptz CreatedAt
    }

    CompanyInvitations {
        int Id PK
        int CompanyId FK
        string Email
        string Role
        string TokenHash "SHA-256 tokenu z linku"
        timestamptz ExpiresAt "7 dni"
        timestamptz AcceptedAt
        timestamptz RevokedAt
    }

    Payments {
        int Id PK
        int CompanyId FK
        int InvoiceId FK "albo"
        int ReceivedInvoiceId FK "albo (CHECK: dokładnie jedno)"
        date PaidOn
        numeric Amount "w walucie faktury"
        string Note
        timestamptz CreatedAt
        bool FromInvoice "z oznaczenia Zaplacono w fakturze (nieusuwalna)"
    }
```

## Opis tabel

| Tabela | Rola |
|---|---|
| `AspNetUsers` | Konta użytkowników (ASP.NET Core Identity): e-mail, hash hasła, blokady konta. |
| `Companies` | Firma użytkownika: sprzedawca na fakturach sprzedażowych, nabywca na fakturach z KSeF. Zawiera zaszyfrowany token KSeF. |
| `Customers` | Książka adresowa kontrahentów firmy (B2B z NIP lub B2C bez NIP). |
| `Products` | Katalog towarów i usług firmy - podpowiedzi nazwy, ceny i stawki na fakturze (D35). Faktura nie odwołuje się do katalogu; dane są kopiowane do `InvoiceItems`. |
| `EmailMessages` | Kolejka i historia wiadomości e-mail (outbox, D36): wysyła je usługa w tle z ponawianiem; załączniki powstają przy wysyłce z faktury `InvoiceId`. Wiadomości systemowe konta (potwierdzenie adresu, reset hasła, zmiana adresu) nie mają firmy (`CompanyId` puste - D53). |
| `EmailQuotas` | Dzienne liczniki limitów poczty (klucz `company:{id}` lub `global`, dzień czasu polskiego, liczba) - zwiększane atomowo jednym poleceniem SQL, więc równoległe żądania nie przekroczą limitu (D53). |
| `RecurringInvoices` | Harmonogramy faktur cyklicznych (D39): usługa w tle tworzy w terminie szkic na wzór faktury `TemplateInvoiceId`. |
| `CompanyMembers` | Dostęp pracowników i księgowych do firmy z rolą (D46); właściciel - `Companies.OwnerId`. |
| `CompanyInvitations` | Zaproszenia do firmy: adres, rola, skrót tokenu z linku, ważność, przyjęcie lub odwołanie. |
| `Invoices` | Faktury sprzedażowe: nagłówek, kopie danych stron, sumy, status i numer KSeF. |
| `InvoiceItems` | Pozycje faktury (FaWiersz). |
| `KsefSubmissions` | Historia prób wysyłki faktury do KSeF: wysłany XML, skrót, numery referencyjne, status, numer KSeF, UPO. |
| `DataProtectionKeys` | Klucze ASP.NET Core Data Protection (szyfrowanie tokenów KSeF i ciasteczek sesji), rotowane automatycznie. |
| `Payments` | Rozliczenia: wpłaty za faktury wystawione i zapłaty za otrzymane (D30). Stan rozliczenia jest wyliczany z sumy płatności, a nie przechowywany. |
| `ReceivedInvoices` | Faktury zakupowe pobrane z KSeF (tylko do odczytu), z pełnym XML. Jedyne pola zmieniane przez użytkownika to wynik sprawdzenia rachunku na białej liście (D29). |

## Kluczowe reguły

**Niezmienność wystawionych faktur.** Dane sprzedawcy i nabywcy są kopiowane na fakturę w chwili wystawienia
(`Seller_*`, `Buyer_*`). Późniejsza zmiana danych firmy lub kontrahenta nie zmienia faktur już wystawionych.
`CustomerId` jest tylko informacją, z którego kontrahenta skopiowano dane.

**Wysłany XML jest dokumentem.** Prawnie wiążąca jest faktura w postaci XML przesłana do KSeF, dlatego
`KsefSubmissions.SentXml` przechowuje dokładnie wysłaną treść, a `InvoiceHash` jej skrót SHA-256
(potrzebny do kodu QR weryfikacji faktury).

**Historia wysyłek.** Faktura może być wysyłana kilka razy (np. odrzucenie z powodu błędu walidacji, poprawka,
ponowna wysyłka). Każda próba jest osobnym wierszem `KsefSubmissions`. Udana próba kopiuje numer KSeF
i datę przyjęcia do `Invoices`, żeby listy i wyszukiwanie nie wymagały złączeń.

**Faktury korygujące (D32).** Korekta to wiersz `Invoices` z `Kind = Correction`, kopią danych faktury
korygowanej i nabywcy oraz pozycjami w dwóch grupach: stan przed korektą (`BeforeCorrection = true`, pozycje 1..n)
i stan po korekcie (kolejne pozycje). Kwoty korekty (`TotalNet/TotalVat/TotalGross`) to różnica po - przed,
więc mogą być ujemne. Kwota należna faktury korygowanej = jej brutto + różnice z korekt przekazanych do KSeF.

**Cykl życia faktury.** `Draft` (edycja możliwa) → `Pending` (wysłana, KSeF przetwarza asynchronicznie)
→ `Accepted` (numer KSeF, dokument ostateczny) lub `Rejected` (po poprawie można wysłać ponownie).

**Usuwanie.**
- `Companies`, `Customers`, `Invoices` są usuwane miękko (`IsDeleted`). Rekord zostaje w bazie i jest ukrywany
  globalnym filtrem zapytań EF Core. Zamiana usunięcia na miękkie odbywa się automatycznie w `SaveChanges`.
- Klucze obce do faktur i od faktur mają `ON DELETE RESTRICT`: baza nie pozwoli fizycznie usunąć firmy lub
  kontrahenta, do którego odwołują się faktury, ani faktury z historią wysyłek do KSeF.
- Jedynie pozycje faktury (`InvoiceItems`) są usuwane kaskadowo, bo są częścią faktury.
- Faktura z `PaidOn` (zapłacona przy wystawieniu, D33) przy wysyłce do KSeF otrzymuje płatność z `FromInvoice = true`
  na kwotę brutto. Takiej płatności nie można usunąć, bo odpowiada jej oznaczenie w fakturze w KSeF.
- Płatności (`Payments`) to zapis pomocniczy użytkownika, nie dokument podatkowy - błędnie zarejestrowaną
  płatność usuwa się fizycznie.

**Unikalność** (indeksy częściowe PostgreSQL, z pominięciem usuniętych rekordów):
- numer faktury w ramach firmy: `(CompanyId, Number)`,
- NIP kontrahenta w ramach firmy: `(CompanyId, Nip)`, z pominięciem kontrahentów bez NIP,
- jedna firma na konto: `OwnerId`,
- numer KSeF faktury sprzedażowej i zakupowej - w ramach firmy `(CompanyId, KsefNumber)`, co zapobiega podwójnemu
  pobraniu. Kilka firm w aplikacji może mieć ten sam NIP (np. właściciel i biuro rachunkowe na osobnych kontach)
  i każda importuje te same faktury z KSeF - numer KSeF nie jest więc unikalny globalnie (D56).

**Zgodność ze schemą FA(3).**
- Precyzja liczb odpowiada typom schemy: ilość `numeric(22,6)` (TIlosci), cena jednostkowa `numeric(22,8)`
  (TKwotowy2), kwoty `numeric(18,2)` (TKwotowy).
- Stawka VAT to wyliczenie obejmujące pełną listę TStawkaPodatku (23, 22, 8, 7, 5, 4, 3, 0 KR, 0 WDT, 0 EX,
  zw, oo, np I, np II), a nie liczba. Zgodność listy z XSD sprawdza test automatyczny.
- Forma płatności odpowiada TFormaPlatnosci (1-7).
- Kraj zapisany jest kodem ISO (KodKraju), a nie nazwą.
- Daty dokumentu (wystawienia, sprzedaży, płatności) mają typ `date`, a znaczniki czasu systemowe
  typ `timestamptz` (UTC).
- Wyliczenia (status, stawka VAT, forma płatności) zapisywane są w bazie jako tekst, co ułatwia odczyt danych
  i jest odporne na zmianę kolejności wartości w kodzie.

**Współbieżność.** Faktura ma znacznik wersji opartego na kolumnie systemowej PostgreSQL `xmin`.
Równoczesna modyfikacja tej samej faktury (np. podwójne kliknięcie „wyślij”) kończy się wyjątkiem
`DbUpdateConcurrencyException`, a nie podwójną wysyłką.

**Izolacja danych.** Każda tabela biznesowa jest powiązana z firmą (`CompanyId`), a firma z kontem użytkownika.
API będzie filtrować wszystkie zapytania po firmie zalogowanego użytkownika (etap 3).
