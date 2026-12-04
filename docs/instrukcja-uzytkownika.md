# Instrukcja użytkownika

Aplikacja Fakturowanie KSeF służy do wystawiania faktur VAT, wysyłania ich do Krajowego Systemu e-Faktur (KSeF)
i odbierania faktur od kontrahentów. **Wersja testowa** komunikuje się wyłącznie ze środowiskiem testowym KSeF:
faktury nie mają mocy prawnej. Używaj wyłącznie danych fikcyjnych.

## Jak poruszać się po aplikacji

Menu po lewej stronie jest pogrupowane według zadań: **Sprzedaż** (faktury, faktury cykliczne, kontrahenci, katalog),
**Zakupy** (faktury otrzymane), **Raporty** (eksport dla księgowej) i **Ustawienia** (firma, konto). Wyróżniony
przycisk **Nowa faktura** na górze menu otwiera formularz wystawiania. Na dole menu widać aktywną firmę i Twoją rolę.

W górnym pasku są: wyszukiwarka faktur (numer, nabywca, NIP), oznaczenie **KSeF testowy**, przełącznik **trybu
ciemnego** (ikona księżyca/słońca - wybór jest zapamiętywany), Twoje konto i przycisk wylogowania. Na telefonie menu
otwiera się przyciskiem ☰ w lewym górnym rogu.

![Tryb ciemny](zrzuty/38-tryb-ciemny.png)

## 1. Konto

**Rejestracja.** Wybierz „Zarejestruj się”, podaj e-mail i hasło. Hasło musi mieć co najmniej 8 znaków,
w tym wielką i małą literę, cyfrę oraz znak specjalny. Po rejestracji aplikacja wyśle na podany adres link
potwierdzający (ważny 24 godziny) - kliknij go, a potem zaloguj się i uzupełnij dane firmy. Bez potwierdzenia adresu
logowanie nie jest możliwe; na stronie logowania możesz wysłać link ponownie.

**Nie pamiętasz hasła?** Wybierz ten link na stronie logowania i podaj adres konta. Jeśli konto istnieje, dostaniesz
link do ustawienia nowego hasła (ważny 1 godzinę, działa raz). Logowanie dwuskładnikowe pozostaje włączone, a inne
sesje zostają wylogowane.

**Zmiana adresu e-mail.** Na stronie **Bezpieczeństwo konta** podaj nowy adres i hasło (oraz kod z aplikacji, jeśli
masz włączone logowanie dwuskładnikowe). Na nowy adres przyjdzie link potwierdzający, a na dotychczasowy -
powiadomienie. Adres zmieni się dopiero po kliknięciu linku; od tej chwili logujesz się nowym adresem.

![Potwierdzenie adresu po rejestracji](zrzuty/38-potwierdz-adres.png)

![Logowanie](zrzuty/00-logowanie.png)

**Logowanie i wylogowanie.** Sesja trwa 8 godzin i wydłuża się przy aktywności. Po 5 nieudanych próbach logowania
konto jest blokowane na 15 minut. Przycisk „Wyloguj” znajduje się w prawym górnym rogu.

### Logowanie dwuskładnikowe

Kliknij swój adres e-mail w górnym pasku (albo **Konto i bezpieczeństwo** w menu), aby otworzyć stronę **Bezpieczeństwo konta**. Wybierz **Włącz logowanie
dwuskładnikowe**, zeskanuj kod QR w aplikacji uwierzytelniającej (np. Google Authenticator, Microsoft Authenticator)
i wpisz pokazany przez nią 6-cyfrowy kod. Zapisz 10 kodów odzyskiwania - każdy pozwala zalogować się raz, gdy nie masz
dostępu do telefonu. Od tej pory po wpisaniu hasła aplikacja poprosi o kod z telefonu. Wyłączenie zabezpieczenia
i wygenerowanie nowych kodów odzyskiwania wymagają podania hasła i kodu. Pięć pomyłek (w haśle lub kodzie) blokuje
konto na 15 minut - tak samo jak przy logowaniu. Po włączeniu lub wyłączeniu 2FA i po zmianie hasła pozostałe sesje
(np. na innym komputerze) wygasają i trzeba zalogować się ponownie.

![Włączanie logowania dwuskładnikowego](zrzuty/31-logowanie-dwuskladnikowe.png)

## 2. Moja firma i integracja z KSeF

W menu **Moja firma** uzupełnij dane, które pojawią się jako sprzedawca na fakturach: nazwę, NIP, adres
i rachunek bankowy. Rachunek będzie podpowiadany na fakturach płatnych przelewem.

W sekcji **Integracja z KSeF** skonfiguruj token, bez którego nie można wysyłać ani odbierać faktur:
- **Zapisz token**: wklej token wygenerowany w Aplikacji Podatnika KSeF. Aplikacja sprawdzi go w KSeF przed zapisaniem.
- **Wygeneruj token testowy**: aplikacja sama utworzy token w testowym KSeF dla NIP-u firmy.

Token jest przechowywany w postaci zaszyfrowanej i nie jest nigdy wyświetlany.

![Moja firma i integracja z KSeF](zrzuty/03-moja-firma-i-ksef.png)

## 3. Kontrahenci

W menu **Kontrahenci** możesz prowadzić książkę adresową nabywców: firmy z NIP-em lub osoby prywatne.
Wyszukiwanie działa po nazwie i NIP. Zmiana danych kontrahenta nie zmienia faktur już wystawionych.

![Formularz kontrahenta](zrzuty/04-kontrahent-formularz.png)

**Dane z wykazu podatników VAT.** Wpisz NIP i wybierz **Pobierz z wykazu VAT**: nazwa i adres uzupełnią się
na podstawie wykazu Ministerstwa Finansów (tzw. Biała lista). Pod polem pojawi się data stanu danych i status VAT,
a ostrzeżenie, jeśli podmiot nie jest czynnym podatnikiem VAT. Ten sam przycisk działa przy NIP-ie nabywcy
wpisywanym ręcznie na fakturze i w danych Twojej firmy (tam podpowiada też rachunek bankowy). Dzienna liczba
sprawdzeń jest ograniczona; po jej wyczerpaniu dane można wpisać ręcznie.

![Kontrahent uzupełniony z wykazu VAT](zrzuty/15-kontrahent-z-wykazu-vat.png)

**Katalog towarów i usług.** W menu **Katalog** zapisz towary i usługi, które często sprzedajesz: nazwę,
jednostkę, cenę netto i stawkę VAT. Na fakturze pole nazwy pozycji podpowiada nazwy z katalogu, a po wybraniu jednej
z nich jednostka, cena i stawka uzupełnią się same (możesz je zmienić). Pozycję wpisaną na fakturze, której nie ma
w katalogu, dodasz przyciskiem **zapisz w katalogu** pod jej nazwą. Zmiana lub usunięcie pozycji katalogu nie zmienia
wystawionych faktur.

![Katalog towarów i usług](zrzuty/23-katalog.png)

![Pozycja z katalogu na fakturze](zrzuty/24-pozycja-z-katalogu.png)

## 4. Wystawianie faktury

Wybierz **Nowa faktura** (wyróżniony przycisk na górze menu). Formularz ma trzy ponumerowane kroki, a po prawej
stronie stale widać **podsumowanie** (netto, VAT i brutto według stawek) z przyciskiem zapisu:
1. **Nabywca**: wybierz kontrahenta z listy albo wpisz dane ręcznie (NIP + „Pobierz z wykazu VAT” uzupełni resztę).
2. **Numer, daty i płatność**: zostaw puste pole numeru, a aplikacja nada kolejny numer (np. `FV/1/11/2026`);
   data wystawienia i sprzedaży (jeśli inna), waluta, forma płatności, termin (przyciski 7, 14 lub 30 dni) i rachunek.
3. **Pozycje**: nazwa (podpowiedzi z katalogu), jednostka, ilość, cena netto i stawka VAT - każda pozycja ma nazwę
   w pierwszej linii i liczby w drugiej. Wartości liczą się na bieżąco. Przy stawce „zw” podaj podstawę prawną zwolnienia.

**Zapisz fakturę** zapisuje ją jako **szkic**, który możesz jeszcze edytować lub usunąć.

![Nowa faktura](zrzuty/06-nowa-faktura.png)

**Wystaw podobną.** W podglądzie dowolnej faktury przycisk **Wystaw podobną** otwiera formularz nowej faktury
wypełniony danymi wzoru: nabywcą, pozycjami, podstawą zwolnienia i warunkami płatności. Numer zostanie nadany
nowy, data wystawienia to dzisiaj, a termin płatności zachowuje ten sam odstęp dni co we wzorze. Przydaje się przy
fakturach powtarzalnych, np. comiesięcznym abonamencie. Nic nie jest zapisywane, dopóki nie wybierzesz
**Zapisz fakturę**.

![Wystaw podobną](zrzuty/18-wystaw-podobna.png)

### Faktura w walucie obcej

W polu **Waluta** wybierz np. EUR. Aplikacja pobierze kurs średni NBP z ostatniego dnia roboczego przed dniem sprzedaży
(albo wystawienia) i pod sumami pokaże kurs, numer tabeli NBP i podatek VAT w PLN - tak, jak wymaga ustawa. Kurs
ustalany jest ponownie przy zapisie, więc zmiana daty sprzedaży zmienia też kurs. Na PDF i w XML wysyłanym do KSeF
znajdą się kwoty w walucie oraz podatek w PLN. Należności na pulpicie sumują tylko faktury w PLN.

![Faktura w walucie obcej](zrzuty/33-faktura-w-walucie.png)

### Faktura proforma

Jeśli chcesz najpierw wysłać klientowi dokument do zapłaty (np. przedpłata), w formularzu nowej faktury wybierz
**Faktura proforma**. Proforma dostaje numer z serii `PRO/…`, nie jest wysyłana do KSeF i nie jest fakturą VAT
(tak oznaczony jest też PDF). Możesz ją wysłać e-mailem. Po zapłacie otwórz proformę i wybierz **Wystaw fakturę VAT** -
powstanie szkic faktury z tymi samymi danymi, który sprawdzasz i wysyłasz do KSeF.

![Faktura proforma](zrzuty/32-faktura-proforma.png)

### Faktury cykliczne

Jeśli co miesiąc (kwartał, rok) wystawiasz tę samą fakturę, otwórz ją i wybierz **Ustaw jako cykliczną**. Podaj okres,
datę pierwszego wystawienia i opcjonalnie datę końcową. W wyznaczonym dniu aplikacja przygotuje **szkic** na wzór tej
faktury: z aktualnymi danymi kontrahenta, nowym numerem, dzisiejszą datą wystawienia i terminem płatności z tym samym
odstępem. Szkic nie jest wysyłany do KSeF automatycznie - sprawdź go (np. cenę) i wyślij. Harmonogramy znajdziesz
w menu **Faktury cykliczne**; możesz je wstrzymać, zmienić lub usunąć (faktury już utworzone pozostają).
Jeśli szkicu nie uda się utworzyć z przyczyny technicznej, przy harmonogramie pojawi się opis błędu, a aplikacja
spróbuje ponownie; po 3 kolejnych dniach błędów harmonogram zostanie wstrzymany - wznów go po sprawdzeniu faktury-wzoru.
Gdy usuniesz fakturę-wzór, harmonogram jest wstrzymywany od razu.

![Harmonogram faktury cyklicznej](zrzuty/28-faktura-cykliczna.png)

![Lista faktur cyklicznych](zrzuty/29-faktury-cykliczne-lista.png)

## 5. Wysyłka do KSeF

**Strona faktury** ma dwie kolumny. Po lewej jest sama faktura (sprzedawca, nabywca, pozycje, podsumowanie i płatność),
po prawej: **Rozliczenie** (wpłaty), **E-mail** (wysyłka i przypomnienia) oraz **Dokumenty i dalsze kroki** - PDF, XML,
UPO, korekta, „Wystaw podobną” i „Ustaw jako cykliczną”. Najważniejsza akcja (np. **Wyślij do KSeF**) jest zawsze
w nagłówku obok statusu faktury. Na telefonie prawa kolumna przesuwa się pod fakturę.

W podglądzie szkicu wybierz **Wyślij do KSeF** i potwierdź. Faktura otrzyma status „Wysłana do KSeF”,
a strona będzie odświeżać się automatycznie.

**Wymaga wyjaśnienia.** Jeśli faktura trafiła do KSeF, ale przez 24 godziny nie dostała statusu końcowego (albo nie
da się go sprawdzić, np. po usunięciu tokenu), zobaczysz komunikat „Wymaga wyjaśnienia”. Faktura mogła już trafić do
KSeF, dlatego aplikacja nie oznacza jej jako odrzuconej i nie pozwala wysłać jej ponownie (ryzyko duplikatu). Wybierz
**Sprawdź ponownie w KSeF** albo sprawdź fakturę w Aplikacji Podatnika KSeF. Tokenu KSeF nie można usunąć, dopóki
firma ma faktury w trakcie wysyłki.

![Faktura wymagająca wyjaśnienia](zrzuty/39-wymaga-wyjasnienia.png)

![Faktura w trakcie wysyłki](zrzuty/08-faktura-wysylana.png)

Po kilku sekundach KSeF nada fakturze **numer KSeF**, a status zmieni się na „Przyjęta w KSeF”. Od tej chwili
faktura jest dokumentem ostatecznym i nie można jej zmienić. Dostępne są przyciski:
- **Pobierz UPO**: urzędowe poświadczenie odbioru faktury przez KSeF (jeśli KSeF nie udostępni go w ciągu 7 dni,
  pojawi się przycisk **Pobierz UPO z KSeF**),
- **Pobierz PDF**: wydruk faktury z kodem QR weryfikacji,
- **Pobierz XML (FA(3))**: faktura w postaci przesłanej do KSeF.

![Faktura przyjęta w KSeF](zrzuty/09-faktura-przyjeta-w-ksef.png)

Jeśli KSeF **odrzuci** fakturę, zobaczysz kod błędu i jego opis. Popraw fakturę („Edytuj”) i wyślij ją ponownie.

**Faktura korygująca.** Jeśli faktura przyjęta w KSeF zawiera błąd albo udzielasz rabatu lub przyjmujesz zwrot,
wybierz w jej podglądzie **Wystaw korektę**. Formularz pokazuje stan przed korektą i pozycje do zmiany: popraw
cenę, ilość lub stawkę, dodaj albo usuń pozycje (usunięcie wszystkich oznacza korektę do zera). Podaj przyczynę
korekty. Na bieżąco widać różnicę. Korekta dostaje numer z serii `KOR/…` i wysyłasz ją do KSeF jak zwykłą
fakturę. Na fakturze korygowanej pojawia się lista korekt, a kwota do zapłaty w rozliczeniu uwzględnia korekty
(po obniżce kwoty już opłaconej faktury aplikacja pokaże nadpłatę do zwrotu). Kolejną korektę tej samej faktury
wystawisz po przyjęciu poprzedniej przez KSeF. Stan przed korektą to stan po ostatniej korekcie przyjętej przez KSeF,
z kwotami takimi jak na dokumencie (np. po rabacie). Faktury wystawionej w innym programie nie da się skorygować
w aplikacji, jeśli jej kwot nie można odtworzyć z pozycji (np. ceny brutto, inna metoda liczenia VAT, wcześniejsza
korekta metodą różnicową) - wtedy wystaw korektę w programie, w którym wystawiono fakturę.

![Formularz korekty](zrzuty/19-korekta-formularz.png)

![Faktura korygująca przyjęta w KSeF](zrzuty/20-korekta-przyjeta.png)

### Wysyłka faktury e-mailem

Fakturę przyjętą w KSeF wyślesz nabywcy przyciskiem **Wyślij e-mailem** w sekcji **E-mail**. Adres podpowiada się
z danych kontrahenta. Możesz dopisać krótką wiadomość. W załączniku nabywca dostanie PDF z kodem QR i plik XML faktury.
Odpowiedzi trafią na adres e-mail Twojej firmy. Wiadomość jest wysyłana w tle - stan (*w kolejce*, *wysłano*,
*błąd wysyłki*) widać w historii pod formularzem. Przy chwilowej awarii serwera poczty aplikacja ponawia wysyłkę.

W wersji deweloperskiej wiadomości nie trafiają do prawdziwych odbiorców - przechwytuje je skrzynka testowa
Mailpit (http://localhost:8025).

![Wysyłka faktury e-mailem](zrzuty/25-wysylka-email.png)

## 6. Wydruk (PDF) i kod QR

PDF zawiera kod QR weryfikacji z numerem KSeF pod spodem. Odbiorca, który dostał fakturę poza KSeF
(e-mailem, w wydruku), może zeskanować kod, żeby sprawdzić, czy faktura znajduje się w KSeF, i pobrać jej XML.
PDF szkicu jest oznaczony jako dokument niebędący fakturą.

![Wydruk PDF](zrzuty/14-wydruk-pdf.png)

## 7. Rozliczenia (płatności)

Pod danymi faktury przekazanej do KSeF znajduje się sekcja **Rozliczenie**. Rejestruj w niej wpłaty od nabywcy:
datę, kwotę (domyślnie pozostała do zapłaty) i uwagi, np. „zaliczka”. Aplikacja pokazuje stan: *Nieopłacona*,
*Częściowo opłacona*, *Opłacona* lub *Po terminie*. Przycisk **Oznacz jako opłaconą** rejestruje wpłatę pozostałej
kwoty z dzisiejszą datą. Błędnie zarejestrowaną wpłatę usuniesz przyciskiem ✕. Tak samo rejestrujesz zapłaty za
faktury otrzymane. Szkice i faktury odrzucone nie podlegają rozliczeniu.

![Rozliczenie faktury](zrzuty/17-rozliczenie-faktury.png)

Jeśli nabywca zapłacił od razu (gotówką, kartą, przedpłatą), zaznacz w formularzu faktury **Zapłacono przy
wystawieniu** i podaj datę zapłaty (nie późniejszą niż data wystawienia). Termin płatności nie jest wtedy potrzebny.
Informacja o zapłacie trafi do KSeF razem z fakturą, a po wysyłce faktura od razu jest *Opłacona*. Tej wpłaty nie
można usunąć, bo jest zapisana w fakturze w KSeF (oznaczenie „w fakturze”).

![Zapłacono przy wystawieniu](zrzuty/21-zaplacono-przy-wystawieniu.png)

**Przypomnienia o płatności.** Przy fakturze z kwotą do zapłaty w sekcji **E-mail** jest przycisk
**Przypomnij o płatności**. Nabywca dostanie wiadomość z kwotą pozostałą do zapłaty, terminem, numerem rachunku
i fakturą w załączniku. Na stronie **Moja firma** w sekcji **Powiadomienia e-mail** możesz włączyć przypomnienia
automatyczne: pierwsze po wybranej liczbie dni od terminu, kolejne co 7 dni, najwyżej 3 do jednej faktury. Trafiają
na adres e-mail kontrahenta (albo na adres, na który wysłano fakturę) i ustają po zarejestrowaniu pełnej wpłaty.

![Ustawienia powiadomień](zrzuty/26-ustawienia-powiadomien.png)

![Przypomnienie o płatności](zrzuty/27-przypomnienie-o-platnosci.png)

Listy faktur mają filtr **Płatność** (nieopłacone, po terminie, opłacone), a pulpit pokazuje sumę **należności**
i **zobowiązań**, w tym kwoty po terminie. Kliknięcie kwoty otwiera listę odpowiednich faktur.

## 8. Lista faktur i pulpit

W menu **Faktury** jest lista faktur z wyszukiwaniem (numer, nabywca, NIP, numer KSeF), zakładkami statusu
(Wszystkie / Szkice / Wysłane / W KSeF / Odrzucone), filtrami płatności i dat oraz stronicowaniem. Wyszukiwarka
w górnym pasku działa z każdej strony. Na telefonie każda faktura jest pokazana jako karta: numer i kwota u góry,
nabywca, status KSeF i płatności poniżej.

**Pulpit** zaczyna się od karty **Do zrobienia** - aplikacja sama podpowiada następny krok: szkice do wysłania
do KSeF, faktury odrzucone do poprawy, faktury po terminie, zaległe faktury kosztowe i brak połączenia z KSeF.
Każda sprawa ma przycisk, który otwiera właściwą listę. Obok jest stan połączenia z KSeF (token, ostatnie pobranie,
liczba faktur w każdym statusie), a niżej kafelki: sprzedaż i koszty netto w bieżącym miesiącu (z trendem i wynikiem
poprzedniego miesiąca), należności i zobowiązania.

![Lista faktur](zrzuty/10-lista-faktur.png)

![Pulpit](zrzuty/11-pulpit.png)

### Wykresy na pulpicie

Pod podsumowaniem należności pulpit pokazuje wykres sprzedaży i kosztów netto w ostatnich 12 miesiącach,
należności według liczby dni po terminie oraz największych nabywców (kliknięcie nazwy otwiera ich faktury).
Po najechaniu na kolumnę widać dokładną kwotę, a wszystkie wartości są w tabeli **Dane w tabeli** pod wykresem.

![Pulpit z wykresami](zrzuty/30-pulpit-wykresy.png)

### Faktury wystawione poza aplikacją

Jeśli część faktur wystawiasz w innym programie albo w aplikacji Ministerstwa Finansów, aplikacja pobierze je z KSeF
(automatycznie co 15 minut albo przyciskiem **Pobierz z KSeF wystawione poza aplikacją** na liście faktur). Są oznaczone
jako „spoza aplikacji” i tylko do odczytu, ale możesz rejestrować do nich wpłaty, wysłać je e-mailem i wystawić korektę.

![Import faktur sprzedażowych z KSeF](zrzuty/34-import-sprzedazy-z-ksef.png)

## 9. Faktury otrzymane

W menu **Faktury otrzymane** znajdują się faktury wystawione na NIP Twojej firmy przez innych podatników,
pobrane z KSeF. Aplikacja pobiera je automatycznie co 15 minut. Możesz też wybrać **Pobierz z KSeF**,
nie częściej niż raz na minutę. Nowa faktura jest dostępna do pobrania zwykle kilka minut po jej wystawieniu.

![Faktury otrzymane](zrzuty/12-faktury-otrzymane.png)

Podgląd faktury otrzymanej pokazuje jej pełną treść, a także umożliwia pobranie XML i PDF z kodem QR.

![Faktura otrzymana](zrzuty/13-faktura-otrzymana.png)

**Sprawdzenie rachunku na białej liście.** Przed zapłatą wybierz **Sprawdź rachunek na białej liście** pod danymi
płatności. Aplikacja sprawdzi w wykazie podatników VAT Ministerstwa Finansów, czy rachunek z faktury należy do
sprzedawcy, i zapisze wynik z datą oraz identyfikatorem zapytania MF (warto go zachować jako potwierdzenie).
Przy kwotach powyżej 15 000 zł aplikacja przypomina o sprawdzeniu: zapłata na rachunek spoza wykazu pozbawia prawa
do zaliczenia wydatku do kosztów i grozi solidarną odpowiedzialnością za VAT sprzedawcy. Faktury z rachunkiem
spoza wykazu są oznaczone na liście czerwoną etykietą. Sprawdzenie dotyczy stanu wykazu na dany dzień, dlatego
najlepiej wykonać je w dniu zlecenia przelewu („Sprawdź ponownie”).

![Rachunek sprawdzony na białej liście](zrzuty/16-faktura-otrzymana-biala-lista.png)

### Powiadomienia o nowych fakturach kosztowych

Na stronie **Moja firma** w sekcji **Powiadomienia e-mail** zaznacz **Powiadamiaj mnie o nowych fakturach kosztowych
z KSeF**. Po każdym pobraniu nowych faktur z KSeF dostaniesz jedną wiadomość z ich listą: sprzedawca, kwota i termin
płatności. Przy fakturach powyżej 15 000 zł wiadomość przypomni o sprawdzeniu rachunku sprzedawcy na białej liście.
Adres powiadomień możesz zmienić; puste pole oznacza adres Twojego konta.

## 10. Eksport dla księgowej

W menu **Eksport dla księgowej** wybierz miesiąc (domyślnie poprzedni) albo dowolny okres (od-do). Aplikacja pokaże
liczbę i kwoty faktur sprzedaży (przyjętych w KSeF, według daty wystawienia) i zakupu (według daty otrzymania w KSeF).
Do pobrania są:
- **Zestawienie sprzedaży (CSV)** i **Zestawienie zakupów (CSV)** - otwierają się w Excelu; kwoty netto i VAT
  w kolumnach według stawek,
- **Paczka ZIP** - oba zestawienia oraz pliki XML faktur (w postaci z KSeF) i UPO faktur sprzedaży.

Przed eksportem zakupów zsynchronizuj faktury otrzymane, żeby paczka zawierała najnowsze dokumenty.

![Eksport dla księgowej](zrzuty/22-eksport-dla-ksiegowej.png)

## 11. Aplikacja na telefonie

Aplikację możesz zainstalować na telefonie: otwórz ją w przeglądarce i wybierz **Dodaj do ekranu głównego**
(Chrome: menu ⋮ → *Zainstaluj aplikację*; Safari: *Udostępnij* → *Do ekranu początkowego*). Pojawi się ikona
„Faktury KSeF”, a aplikacja otworzy się w osobnym oknie. Działa tak samo jak w przeglądarce. Na dole ekranu jest
pasek z najczęstszymi miejscami: **Pulpit**, **Faktury**, duży przycisk **+** (nowa faktura), **Otrzymane** i **Więcej**
(pełne menu, dostępne też pod przyciskiem ☰ w górnym pasku). Listy faktur są pokazane jako karty, a formularz faktury
układa pola jedno pod drugim. Do pracy potrzebne jest połączenie z internetem; dane nie są zapisywane na telefonie.

![Pulpit na telefonie](zrzuty/35-telefon-pulpit.png)

![Menu na telefonie](zrzuty/36-telefon-menu.png)

## 12. Księgowa i pracownicy

Na stronie **Moja firma** w sekcji **Użytkownicy firmy** właściciel zaprasza osobę z rolą:
- **księgowa** - widzi faktury i dane firmy, pobiera eksporty, PDF i XML, rejestruje płatności; nie wystawia faktur,
- **pracownik** - wystawia i wysyła faktury do KSeF, prowadzi kontrahentów i katalog; nie zmienia ustawień firmy.

Zaproszona osoba dostaje e-mail z linkiem ważnym 7 dni. Po otwarciu linku zakłada konto (lub loguje się) **na ten sam
adres e-mail** i wybiera **Przyjmij zaproszenie**. Nowe konto trzeba najpierw potwierdzić linkiem z osobnej wiadomości -
po zalogowaniu otwórz ponownie link z zaproszenia. Jeśli poczta nie jest skonfigurowana, właściciel widzi link
i może go przekazać sam. Właściciel może zmienić rolę lub odebrać dostęp. Osoba z dostępem do kilku firm (np. biuro
rachunkowe) przełącza je listą w górnym pasku.

![Użytkownicy firmy](zrzuty/37-uzytkownicy-firmy.png)

## Najczęstsze komunikaty

| Komunikat | Znaczenie i rozwiązanie |
|---|---|
| „Najpierw uzupełnij dane swojej firmy.” | Wypełnij formularz w menu Moja firma. |
| „Najpierw skonfiguruj token KSeF…” | Zapisz lub wygeneruj token w sekcji Integracja z KSeF. |
| „Dane zostały w międzyczasie zmienione…” | Faktura była edytowana w innym oknie. Odśwież stronę i powtórz zmianę. |
| „Faktura o tym numerze już istnieje.” | Zmień numer albo zostaw pole puste (numer automatyczny). |
| „Synchronizacja była uruchomiona przed chwilą…” | Odczekaj minutę przed ponownym pobraniem faktur otrzymanych. |
| „W obecnej wersji obsługiwane są wyłącznie faktury w PLN.” | Ograniczenie wersji MVP. |
| „Podmiotu o tym numerze NIP nie ma w wykazie podatników VAT.” | Podmiot nie jest zarejestrowany jako podatnik VAT (np. osoba prywatna). Wpisz dane ręcznie. |
| „Kwota przekracza pozostałą do zapłaty (…)” | Wpłata większa niż pozostała kwota. Sprawdź kwotę lub zarejestrowane wcześniej wpłaty. |
| „Wykorzystano dzienny limit sprawdzeń w wykazie…” | Wpisz dane ręcznie lub skorzystaj z wykazu następnego dnia. |
