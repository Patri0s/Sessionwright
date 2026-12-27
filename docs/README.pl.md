<div align="center">

<img src="images/logo.png" alt="Logo Sessionwright" width="96" height="96">

# Sessionwright

**Menedżer pulpitu zdalnego dla tych, którzy pracują na wielu serwerach.**

Każda sesja we własnym oknie, wygląd Fluent i wszystko wokół sesji, do czego zwykle potrzeba drugiego narzędzia:<br>
uruchomienie maszyny, sprawdzenie, kto jest zalogowany, wykonanie na niej skryptu.

[![Build](https://github.com/Patri0s/Sessionwright/actions/workflows/build.yml/badge.svg)](https://github.com/Patri0s/Sessionwright/actions/workflows/build.yml)
[![Wydanie](https://img.shields.io/github/v/release/Patri0s/Sessionwright?display_name=tag&sort=semver&color=2f81f7&label=wydanie)](https://github.com/Patri0s/Sessionwright/releases/latest)
![Platforma](https://img.shields.io/badge/Windows-10%20%7C%2011%20x64-0078D4)
![.NET](https://img.shields.io/badge/.NET-10-512BD4)
[![Licencja: MIT](https://img.shields.io/badge/licencja-MIT-2ea043)](../LICENSE)

[**Pobierz**](https://github.com/Patri0s/Sessionwright/releases/latest) ·
[Funkcje](#funkcje) ·
[Pierwsze kroki](#pierwsze-kroki) ·
[Azure](#azure) ·
[Dane](#dane-i-prywatność) ·
[English](../README.md)

<br>

<a href="https://buymeacoffee.com/patri0s"><img src="https://cdn.buymeacoffee.com/buttons/v2/default-yellow.png" alt="Buy Me a Coffee" height="50"></a>

<br>

<img src="images/main.png" alt="Okno główne: połączenia po lewej, otwarte sesje po prawej" width="900">

</div>

## Dlaczego Sessionwright

- **Sesje są oknami.** Każda ma własną pozycję na pasku zadań, pamięta monitor i rozmiar i przechodzi w pełny ekran na wybranych monitorach.
- **Bez przeskoków obrazu.** Zmiana okno ↔ pełny ekran odbywa się pod krótką zasłoną, która znika, gdy serwer narysuje pulpit w nowej rozdzielczości.
- **Maszyna jest częścią połączenia.** Uruchom wyłączoną maszynę Azure, odłóż jej automatyczne wyłączenie, sprawdź, kto jest zalogowany, wykonaj skrypt — bez wychodzenia z aplikacji.
- **Nic nie zostaje przypadkiem.** Sesje rozłączone bez wylogowania są zapamiętywane i pokazywane, więc nic nie działa na serwerze bez Twojej wiedzy.
- **Prywatność.** Hasła są szyfrowane dla Twojego konta Windows albo zostają w Twoim menedżerze haseł, nie ma telemetrii, a aplikacja łączy się tylko z Twoimi serwerami, Azure i źródłem aktualizacji.

## Funkcje

<table>
<tr>
<td width="33%" valign="top">

### Połączenia

- Zagnieżdżone grupy, przeciąganie i upuszczanie
- Ulubione pod <kbd>Ctrl</kbd>+<kbd>1</kbd>…<kbd>9</kbd>
- Biblioteka poświadczeń dziedziczonych z grup
- Hasła z Azure Key Vault, Bitwardena lub KeePassa
- Tak samo dziedziczone ustawienia RDP
- Kolory środowisk, notatki i linki
- Wspólne listy zespołu, bez haseł
- Import z `.rdp`, RDCMan i mRemoteNG

</td>
<td width="33%" valign="top">

### Sesje

- Jedno okno na sesję
- Rozdzielczość podąża za oknem
- Pełny ekran na jednym, wszystkich lub wybranych monitorach
- Wylogowanie, <kbd>Ctrl</kbd>+<kbd>Alt</kbd>+<kbd>Del</kbd>, ponowne łączenie
- Mały podgląd zawsze na wierzchu
- Jakość łącza widoczna od razu
- Przez serwer SSH, z historią każdego połączenia

</td>
<td width="33%" valign="top">

### Maszyny

- Stan maszyny Azure przy połączeniu
- Grupy synchronizowane z subskrypcją
- Uruchamianie, wyłączanie, restart
- Odłożenie lub pominięcie automatycznego wyłączenia
- Uruchamianie maszyn przed początkiem pracy
- Zalogowani użytkownicy: wylogowanie lub rozłączenie
- Biblioteka skryptów z wynikiem w oknie

</td>
</tr>
</table>

### Wyszukiwarka, która jest też wierszem poleceń

Naciśnij <kbd>Ctrl</kbd>+<kbd>F</kbd> i pisz. To samo pole znajduje połączenie, łączy z wpisanym adresem i wykonuje polecenia: `uruchom vm-12`, `uruchom ponownie prod`, `zalogowani na srv01`. Klawisz globalny (ustawiany w Ustawieniach) przywołuje ją z dowolnego miejsca w Windows.

<div align="center">
<img src="images/search.png" alt="Po wpisaniu „restart” lista pokazuje polecenie restartu dla każdej maszyny, której dotyczy" width="900">
</div>

### Skrypty na maszynie

Uruchom PowerShell na maszynie połączenia i przeczytaj wynik w oknie. Na połączeniu powiązanym z Azure nie trzeba otwierać żadnego portu: skrypty idą przez Azure Run Command. Na każdym innym idą przez zdalny PowerShell (WinRM) z poświadczeniem połączenia. Wbudowane: wolne miejsce na dyskach, stan usług, czas działania i najbardziej obciążające procesy, restart IIS, restart usługi batch, oczekujący restart. Własne dodasz w *Więcej → Skrypty*. Zaznacz kilka połączeń albo otwórz menu grupy, a skrypt uruchomi się na wszystkich naraz, z jedną tabelą wyników.

<div align="center">
<img src="images/scripts.png" alt="Biblioteka skryptów" width="700">
</div>

### SSH na tej samej liście

Połączenie może być połączeniem SSH. Otwiera terminal we własnym oknie, z tym samym kolorem środowiska, poświadczeniem, VPN-em i opcjami Azure co sesja pulpitu zdalnego. Samo łączenie wykonuje klient OpenSSH dostarczany z Windows, więc klucze, agent, `~/.ssh/config` i `known_hosts` są te, które już masz; Sessionwright dokłada okno wokół niego: zapisane hasło przekazywane tak, że nigdy nie trafia do wiersza poleceń, odcisk klucza nowego serwera pokazany, zanim mu zaufasz, wyszukiwanie, pliki przeciągane na terminal, serwer pośredni i przekierowania portów wybierane w ustawieniach połączenia.

<div align="center">
<img src="images/terminal.png" alt="Okno terminala z otwartym polem wyszukiwania" width="800">
</div>

### Więcej szczegółów

<details>
<summary><b>Połączenia</b></summary>

- Drzewo połączeń w zagnieżdżonych grupach, przeciąganie i upuszczanie, ulubione, zaznaczanie wielu naraz. Widok kompaktowy (*Ustawienia → Wygląd*) pokazuje jeden wiersz na połączenie z adresem po najechaniu, filtr pokazuje tylko dostępne połączenia albo te z otwartą sesją, a zwinięta grupa mówi, ile połączeń zawiera.
- Biblioteka poświadczeń. Hasła są szyfrowane dla Twojego konta Windows (DPAPI) albo Twoim hasłem głównym i mogą być dziedziczone z grupy.
- Albo hasło poświadczenia zostaje w Twoim menedżerze haseł i jest odczytywane przy każdym połączeniu: sekret Azure Key Vault (kontem Azure, na które się zalogowano), element Bitwardena (przez Bitwarden CLI, `bw`) albo wpis KeePassa (przez `keepassxc-cli` z KeePassXC, który otwiera też bazy KeePass). Bitwarden i KeePass pytają o swoje hasło raz po każdym uruchomieniu Sessionwright i trzymają je tylko w pamięci. *Sprawdź* obok odczytuje hasło raz, żeby pokazać, że działa.
- Ustawienia RDP dziedziczone tak samo: połączenie → najbliższa grupa → ustawienia domyślne.
- Kolory środowisk (np. czerwony dla produkcji) widoczne w wierszu, w oknie sesji i na pasku pełnego ekranu.
- Notatki i linki przy połączeniu lub grupie; link grupy może być szablonem (`https://{name}.example.com`).
- Dostępność hostów widoczna od razu (test TCP portu RDP).
- Wspólne listy dla zespołu: plik na OneDrive, udziale sieciowym albo pod adresem https pokazuje się pod Twoją grupą, tylko do odczytu. Nie zawiera haseł: własne poświadczenie, VPN i kolor ustawiasz na grupie, a połączenia z listy je dziedziczą. Lista jest wczytywana przy każdym starcie, a gdy udział jest niedostępny, pokazuje się z kopii na Twoim komputerze.
- Pulpit zdalny przez połączenie SSH: dla serwera, którego port RDP nie jest dostępny z Twojego komputera, Sessionwright otwiera tunel przez wybrane połączenie SSH (z jego użytkownikiem, plikiem klucza i zapisanym hasłem) i łączy się przez niego. Na serwerze nie trzeba niczego instalować, a tunel kończy się razem z sesją.
- Przed połączeniem VPN skonfigurowany w Windows (logowanie poświadczeniem połączenia, hasło przekazywane bezpośrednio do Windows) albo dowolne polecenie: tylko wtedy, gdy serwer nie odpowiada, a sesja łączy się, gdy odpowie.
- Linki do połączenia: *Kopiuj link do połączenia*, wklej do czatu, wiki albo maila, a kliknięcie otworzy ten sam serwer u każdego, kto ma Sessionwright, z jego własnymi poświadczeniami. To link https do małej strony, która przekazuje go do aplikacji; adres serwera po `#` nie opuszcza przeglądarki. Serwer spoza listy wymaga potwierdzenia.
- Import z `.rdp`, Remote Desktop Connection Manager (`.rdg`) i mRemoteNG (`confCons.xml`); eksport z hasłami chronionymi wybranym hasłem.

</details>

<details>
<summary><b>Terminal SSH</b></summary>

- `ssh.exe` z Windows w oknie: rysuje go xterm.js, z dołączoną czcionką Cascadia Mono i ikonami Nerd Font, więc wiersz zachęty w rodzaju Oh My Posh wygląda tak, jak powinien.
- Logowanie poświadczeniem połączenia (zapisane hasło odpowiada tylko na pytanie o własne konto na własnym hoście) albo własnym użytkownikiem i plikiem klucza połączenia; o hasło klucza pyta okno.
- Przy nieznanym serwerze pokazywany jest odcisk jego klucza; zmieniony klucz jest odrzucany z opisem słownym. Klucze zostają w `known_hosts` OpenSSH.
- *Połącz przez* inne połączenie SSH (serwer pośredni, z jego użytkownikiem, plikiem klucza i zapisanym hasłem) oraz przekierowania portów na czas połączenia: `L 5433:db.internal:5432`, `R 8080:localhost:3000`, `D 1080`.
- Pliki i foldery upuszczone na terminal są kopiowane do folderu domowego na serwerze, z paskiem postępu; *Pobierz z serwera* ściąga je z powrotem.
- *Pliki na serwerze* otwiera obok terminala panel z folderami serwera (przez SFTP, z jednym logowaniem, póki jest otwarty): dwuklik otwiera folder albo pobiera plik do Pobranych, pliki upuszczone na panel trafiają do folderu, który pokazuje, a jego menu pobiera w inne miejsce lub kopiuje ścieżkę. Plik lub folder przeciągnięty z panelu do Eksploratora pobiera się tam, gdzie go upuścisz, po jednym naraz.
- <kbd>Ctrl</kbd>+<kbd>C</kbd> kopiuje zaznaczenie (a bez zaznaczenia przerywa), <kbd>Ctrl</kbd>+<kbd>V</kbd> wkleja i pyta przed wklejeniem kilku linii, <kbd>Ctrl</kbd>+<kbd>Shift</kbd>+<kbd>F</kbd> szuka, <kbd>Ctrl</kbd> z kółkiem myszy zmienia rozmiar tekstu.
- Edycja wpisanego tekstu jak w Windows: <kbd>Ctrl</kbd>+<kbd>A</kbd> go zaznacza, <kbd>Shift</kbd> ze strzałkami, <kbd>Home</kbd> i <kbd>End</kbd> zaznacza fragment, pisanie lub <kbd>Backspace</kbd> zastępuje zaznaczenie, a <kbd>Ctrl</kbd>+<kbd>X</kbd> je wycina; <kbd>Ctrl</kbd>+<kbd>Backspace</kbd> usuwa słowo, a <kbd>Ctrl</kbd> ze strzałkami przechodzi o słowo. Programy pełnoekranowe dostają klawisze bez zmian, a ustawienie zostawia je wszystkie powłoce.
- Tytuł okna podąża za tytułem powłoki; terminal, który wypisał coś w tle, dostaje kropkę; przyczyna zakończenia sesji jest opisana słowami, a po utracie połączenia terminal sam łączy się ponownie.
- Pełny ekran z tym samym paskiem co sesja pulpitu zdalnego, mały podgląd zawsze na wierzchu, przyciski pod miniaturą na pasku zadań i własna strona w Ustawieniach.

</details>

<details>
<summary><b>Sesje</b></summary>

- Każda sesja we własnym oknie z własną pozycją na pasku zadań. Rozdzielczość zdalna podąża za oknem.
- Pełny ekran na dowolnym monitorze, na wszystkich albo na wybranych; przeciągnij pasek na inny monitor, a sesja przejdzie za nim.
- Własny ekran statusu podczas łączenia i logowania oraz jednozdaniowy komunikat, gdy połączenie się nie uda.
- Wylogowanie, Ctrl+Alt+Del i ponowne łączenie z paska tytułu, paska pełnego ekranu i miniatury na pasku zadań.
- Mały podgląd sesji zawsze na wierzchu, żeby mieć oko na długi build podczas innej pracy.
- Każde połączenie otwiera się tam, gdzie było ostatnio: monitor, pozycja i rozmiar.
- Ulubione i ostatnie połączenia na liście szybkiego dostępu na pasku zadań.
- Historia każdej sesji i terminala: kiedy, jako kto, jak długo i jak się zakończyła (wylogowanie, sesja zostawiona na serwerze, błąd i jego powód), z wyszukiwaniem, dla wszystkich połączeń albo jednego. Dwuklik łączy ponownie. Tylko na tym komputerze, bez adresów i haseł.

</details>

<details>
<summary><b>Maszyny</b></summary>

- Powiąż połączenie z maszyną Azure: jej stan widać przy połączeniu, a łączenie uruchamia wyłączoną maszynę (po zapytaniu).
- Synchronizuj grupę z Azure: maszyny z subskrypcji (opcjonalnie z jednej grupy zasobów albo z tagiem) stają się jej połączeniami, z adresem publicznym albo prywatnym; nowe maszyny się pojawiają, adresy są aktualne, a nic nie jest usuwane bez pytania. Wystarczy rola bez prawa odczytu zasobów sieciowych: uruchomione maszyny są wtedy pytane o adresy przez Run Command.
- Uruchamianie, wyłączanie (zwolnienie zasobów), restart; odłożenie lub pominięcie automatycznego wyłączenia; uruchamianie maszyn przed początkiem pracy.
- Budzenie maszyny spoza Azure (Wake-on-LAN): podaj adres MAC w połączeniu, a łączenie z wyłączoną maszyną najpierw ją obudzi. Maszyna musi być w tej samej sieci lokalnej co Twój komputer.
- Podgląd zalogowanych na serwerze oraz ich wylogowanie lub rozłączenie bez otwierania sesji.
- Biblioteka skryptów: PowerShell uruchamiany na maszynie, wynik i błędy w oknie.

</details>

<details>
<summary><b>Sama aplikacja</b></summary>

- Polski i angielski, motyw jasny, ciemny i o wysokim kontraście, obsługa czytników ekranu.
- Aktualizuje się w tle; po aktualizacji pokazuje „Co nowego”.
- Może działać w obszarze powiadomień i uruchamiać się razem z Windows.

</details>

## Pierwsze kroki

### Instalacja

Wymaga Windows 10 (1809 lub nowszego) albo 11 (x64). Uprawnienia administratora nie są potrzebne.

1. Pobierz **`Sessionwright-win-Setup.exe`** z [najnowszego wydania](https://github.com/Patri0s/Sessionwright/releases/latest).
2. Uruchom go. Sessionwright instaluje się dla bieżącego użytkownika w `%LocalAppData%\Sessionwright`.

Bez instalatora: **`Sessionwright-win-Portable.zip`** z tej samej strony działa z dowolnego folderu, a z hasłem głównym może trzymać dane obok programu: kopia na pendrivie działa na każdym komputerze. Do wdrożeń na wielu komputerach jest tam też **`Sessionwright-win.msi`**.

Instalator dodaje skrót na pulpicie i w menu Start; każdy z nich można usunąć w *Ustawienia → Ogólne*. Odinstalowanie pyta, czy zachować połączenia i ustawienia, czy je usunąć.

> [!NOTE]
> Instalator nie jest jeszcze podpisany, więc Windows SmartScreen może pokazać „System Windows ochronił ten komputer”. Wybierz **Więcej informacji → Uruchom mimo to**.

Sessionwright sprawdza aktualizacje w tle i instaluje nową wersję po potwierdzeniu albo przy następnym uruchomieniu.

### Pierwsze połączenie

1. **Dodaj połączenie** — *Nowe połączenie*, wpisz host, wybierz lub utwórz poświadczenie.
2. **Połącz** — dwuklik albo <kbd>Ctrl</kbd>+<kbd>F</kbd>, fragment nazwy i <kbd>Enter</kbd>.
3. **Grupuj i koloruj** — przeciągnij połączenia do grup; nadaj grupie kolor i poświadczenie, a wszystko w niej je odziedziczy.

Przechodzisz z innego narzędzia? *Więcej → Import* czyta pliki `.rdp`, `.rdg` i mRemoteNG.

### Klawiatura

| Klawisze | Działanie |
|---|---|
| <kbd>Ctrl</kbd>+<kbd>F</kbd> | Szukaj, połącz z adresem albo wykonaj polecenie |
| <kbd>Ctrl</kbd>+<kbd>N</kbd> | Nowe połączenie |
| <kbd>Ctrl</kbd>+<kbd>1</kbd>…<kbd>9</kbd> | Połącz z ulubionym o tym numerze |
| <kbd>Enter</kbd> / <kbd>F2</kbd> / <kbd>Del</kbd> | Połącz / edytuj / usuń zaznaczony element |
| <kbd>Shift</kbd>+<kbd>↑</kbd>/<kbd>↓</kbd>, <kbd>Ctrl</kbd>+<kbd>A</kbd> | Zaznacz kilka połączeń |
| <kbd>Ctrl</kbd>+<kbd>Z</kbd> | Cofnij ostatnie usunięcie |
| <kbd>Ctrl</kbd>+<kbd>M</kbd> | Maszyny Azure |
| <kbd>Ctrl</kbd>+<kbd>,</kbd> | Ustawienia |
| <kbd>F1</kbd> | Wszystkie skróty |
| <kbd>Ctrl</kbd>+<kbd>Alt</kbd>+<kbd>Enter</kbd> (w sesji) | Pełny ekran / wyjście z pełnego ekranu |
| <kbd>Ctrl</kbd>+<kbd>Alt</kbd>+<kbd>←</kbd> / <kbd>→</kbd> (w sesji) | Poprzednia / następna otwarta sesja |
| <kbd>Ctrl</kbd>+<kbd>Alt</kbd>+<kbd>↓</kbd> | Przełącznik sesji |

## Azure

Zaloguj się w *Ustawienia → Konta Azure*, a potem powiąż połączenie z maszyną w jego edytorze. Sessionwright rozmawia z Azure Resource Manager w Twoim imieniu; to, co działa, zależy od Twojej roli na maszynie:

| Funkcja | Wymaga |
|---|---|
| Stan, uruchamianie, wyłączanie, restart | akcji `Microsoft.Compute/virtualMachines/*` (np. Virtual Machine Contributor) |
| Odłożenie lub pominięcie automatycznego wyłączenia | `Microsoft.DevTestLab/schedules/write` w grupie zasobów |
| Skrypty, zalogowani użytkownicy przez Azure | `Microsoft.Compute/virtualMachines/runCommand/action` |

Skrypty idą przez Azure Run Command: skrypt działa jako SYSTEM, trwa do minuty, a Azure pozwala na jedno polecenie naraz na maszynę.

## Dane i prywatność

| | |
|---|---|
| **Gdzie** | Wszystko jest w `%APPDATA%\Sessionwright\data.json` (inna ścieżka: zmienna `SESSIONWRIGHT_DATA`). Plik jest zapisywany atomowo z kopią zapasową, a uszkodzony zostaje zachowany i odtworzony z ostatniej poprawnej kopii. |
| **Hasła** | Szyfrowane przez Windows DPAPI dla Twojego konta: plik jest bezużyteczny na innym koncie lub komputerze. Albo hasłem głównym (PBKDF2-SHA256, 600 000 iteracji, AES-GCM): plik otwiera się wtedy wszędzie, gdzie je podasz, a zapomnianego hasła głównego nie da się odzyskać. Można nim szyfrować także notatki, a hasła mogą blokować się razem z Windows. Na komputerze z Windows Hello odblokujesz je też odciskiem palca, twarzą lub PIN-em: klucz hasła głównego jest wtedy zaszyfrowany kluczem, który wydaje tylko okno Hello, trzymany wyłącznie na tym komputerze, a hasło główne zostaje drogą wejścia, gdy Hello anulujesz albo się zmieni. Tokeny Azure są w szyfrowanej pamięci MSAL, nigdy w pliku danych. Hasło trzymane w Azure Key Vault, Bitwardenie lub KeePassie w ogóle nie trafia do pliku danych: tylko to, gdzie leży (adres sekretu, element, plik bazy i wpis), a import nigdy nie bierze tego z pliku. |
| **Jeden zapisujący** | Z jednego pliku danych korzysta naraz jeden Sessionwright; drugi informuje o tym, zamiast nadpisywać zmiany. |
| **Telemetria** | Brak. Sessionwright łączy się tylko z Twoimi serwerami, z Azure (po zalogowaniu) i ze źródłem aktualizacji. Poświadczenie powiązane z Bitwardenem uruchamia Bitwarden CLI, które synchronizuje się z Twoim serwerem Bitwardena. |
| **Diagnostyka** | Dziennik jest w `%APPDATA%\Sessionwright\sessionwright.log`. *Ustawienia → Aktualizacje i dane → Zapisz raport problemu* tworzy zip z dziennikiem i plikiem danych bez haseł, notatek, treści skryptów i tajnych części adresów linków. |

Więcej w [SECURITY.md](../SECURITY.md).

## Znane ograniczenia

- **Wylogowanie** używa interfejsu usług pulpitu zdalnego serwera, gdy odpowiada port 445. W przeciwnym razie wpisuje `logoff` w oknie Uruchom sesji pod zasłoną, co zależy od klawiatury i stanu sesji.
- **Pulpit zdalny przez SSH** łączy się z końcem tunelu na Twoim komputerze (127.0.0.1), więc certyfikat serwera nie ma tej nazwy: Pulpit zdalny ostrzega o tym, chyba że w Ustawieniach włączone jest *Łącz bez ostrzeżenia o certyfikacie serwera*.
- **Otwieranie linku w sesji** jest wpisywane tak samo; RDP nie ma do tego kanału.
- **Skrypty** na połączeniu bez powiązania z Azure wymagają zdalnego PowerShella na maszynie: włączony WinRM, dostępny port 5985, konto administratora, a dla maszyny spoza Twojej domeny wpis w `TrustedHosts` na tym komputerze. Nazwy usług we wbudowanych skryptach Dynamics 365 pasują do standardowej maszyny deweloperskiej i mogą wymagać zmiany.
- **SSH** wymaga klienta OpenSSH z Windows (funkcja opcjonalna, domyślnie obecna w Windows 10 i 11) oraz środowiska WebView2 (część Windows 11, w Windows 10 instalowane z Edge). Terminal idzie przez jedno inne połączenie, nie przez ich łańcuch. Połączenie przez inne oraz przekierowania portów były sprawdzane na serwerze testowym na tym samym komputerze, nie w prawdziwych sieciach.
- **Menedżery haseł** wymagają własnych narzędzi: `bw.exe` Bitwardena w PATH, zalogowanego raz przez `bw login` (wersja `bw.cmd` z npm nie jest używana), oraz KeePassXC 2.8 lub nowszego dla KeePassa, którego baza otwiera się tylko hasłem (bez pliku klucza ani klucza sprzętowego). Azure Key Vault wymaga roli *Key Vault Secrets User* w sejfie. Powiązania z menedżerami haseł nie są częścią eksportu.
- **Mały podgląd** pokazuje obraz okna sesji: zminimalizowane okno go nie ma.
- **Wybór monitorów** dla pełnego ekranu był sprawdzany na dwóch monitorach.
- **Aktualizacje** pochodzą z wydań tego repozytorium, a instalator nie jest na razie podpisany.

## Budowanie ze źródeł

Wymaga .NET 10 SDK.

```bash
dotnet build
dotnet test
dotnet run --project src/Sessionwright
```

| Ścieżka | Co zawiera |
|---|---|
| `src/Sessionwright` | Aplikacja (WPF). `RdpSession` hostuje kontrolkę ActiveX RDP, `SessionWindow` obsługuje jedną sesję, `Store` czyta i zapisuje plik danych, `AzureVms` rozmawia z Azure. |
| `tests/Sessionwright.Tests` | Testy jednostkowe warstwy danych, importów, parsowania odpowiedzi Azure i innej logiki bez okna. |
| `tests/smoke.ps1`, `tests/ssh.ps1` | Zbudowana aplikacja sterowana przez UI Automation: jej okna na zmyślonych danych oraz terminal SSH z jednorazowym serwerem (`tests/ssh/server.py`). |
| `build/publish.ps1` | Pakuje wydanie (instalator, zip, pakiety aktualizacji). |
| `.github/workflows` | Build i testy przy każdym wypchnięciu; wydanie po tagu `v*`. |

Źródła w `src/Sessionwright` są ułożone według tego, czego dotyczą, wszystkie w jednej przestrzeni nazw:

| Katalog | Co zawiera |
|---|---|
| `Windows` | Okno główne (po pliku na każdą jego część), edytor, ustawienia i okna dialogowe. |
| `Sessions` | Sesja pulpitu zdalnego: kontrolka, jej okno i to, co dzieje się wokół łączenia. Oraz terminal SSH (`SshWindow`): `ssh.exe` w pseudokonsoli, pokazywany przez stronę z `Assets/terminal`. |
| `Azure` | Maszyny wirtualne Azure: lista, uruchamianie i zatrzymywanie, synchronizacja grupy. |
| `Data` | To, co jest zapisywane (połączenia, grupy, poświadczenia), oraz import i eksport. |
| `Remote` | To, co robi się na samej maszynie: skrypty, zasilanie, zalogowani użytkownicy. |
| `Platform` | Sam Windows: skróty, pasek zadań i zasobnik, aktualizacje, linki, dziennik. |
| `UI` | Małe elementy wspólne dla okien. |

Teksty są w `src/Sessionwright/Loc.cs` (angielski i polski obok siebie); test nie przechodzi, gdy tekstu brakuje, jest wpisany dwa razy albo nie jest już używany. Zmiany widoczne dla użytkownika trafiają do `src/Sessionwright/WhatsNew.cs`, który aplikacja pokazuje po aktualizacji.

<details>
<summary><b>Wydanie nowej wersji</b></summary>

<br>

Wypchnij tag wersji, a GitHub Actions przetestuje, zbuduje i opublikuje wydanie:

```powershell
git tag v1.1.0
git push origin v1.1.0
```

Lokalnie to samo robi skrypt (token z `GITHUB_TOKEN` albo z zalogowanego GitHub CLI):

```powershell
./build/publish.ps1 -Version 1.1.0 -UpdateFeed https://github.com/Patri0s/Sessionwright -Upload
```

- Źródłem aktualizacji może być repozytorium GitHub, folder (UNC lub lokalny) albo adres https z plikami wydania; zwykłe http jest odrzucane.
- `-UpdateFeed` wbudowuje źródło aktualizacji w program.
- Skrypt pobiera poprzednie wydanie ze źródła, więc klienci ściągają tylko pakiet różnicowy.
- Podpisywanie: `-SignParams` (certyfikat z magazynu Windows) albo `-AzureTrustedSignFile` (Azure Trusted Signing). Szczegóły są w nagłówku skryptu.

</details>

## Wsparcie

Sessionwright jest darmowy i taki zostanie. Jeśli oszczędza Ci czas, możesz [postawić mi kawę](https://buymeacoffee.com/patri0s) — to pomaga w wieczorach spędzonych nad nim.

<a href="https://buymeacoffee.com/patri0s"><img src="https://cdn.buymeacoffee.com/buttons/v2/default-yellow.png" alt="Buy Me a Coffee" height="50"></a>

## Współpraca

Zgłoszenia błędów, pomysły i pull requesty są mile widziane — zobacz [CONTRIBUTING.md](../CONTRIBUTING.md). Lukę bezpieczeństwa zgłoś prywatnie, jak opisano w [SECURITY.md](../SECURITY.md).

## Licencja

Sessionwright jest udostępniany na [licencji MIT](../LICENSE). Licencje komponentów, z których jest zbudowany, są w [THIRD-PARTY-NOTICES.md](../THIRD-PARTY-NOTICES.md).

## Zbudowane z

[WPF-UI](https://github.com/lepoco/wpfui) · [Velopack](https://github.com/velopack/velopack) · [CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet) · [Azure.Identity](https://github.com/Azure/azure-sdk-for-net) · [xterm.js](https://github.com/xtermjs/xterm.js) · [WebView2](https://developer.microsoft.com/microsoft-edge/webview2/) · [Cascadia Code](https://github.com/microsoft/cascadia-code) · kontrolka ActiveX pulpitu zdalnego (`mstscax.dll`) i klient OpenSSH dostarczane z Windows
