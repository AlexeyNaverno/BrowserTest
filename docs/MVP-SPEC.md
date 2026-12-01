# OnlyProxyBrowser: минимальный объём и архитектура

Дата: **1 декабря 2026**. Это первичная спецификация и техническая рекомендация, а не готовая сборка браузера.

## Цель

Браузер для Android и Windows, который **не показывает веб-страницы до настройки проверенного прокси**. Все вкладки используют один и тот же маршрут. Если прокси выключен, недоступен, не поддерживает авторизацию или не может быть применён на устройстве, браузер остаётся закрытым/показывает ошибку — прямого fallback нет.

Это не VPN: требование относится только к сетевому трафику вкладок OnlyProxyBrowser, а не к другим приложениям и системным соединениям устройства.

## Выбранная схема (до проверки на целевых устройствах)

```text
Первый запуск: обязательная настройка HTTP, HTTPS или SOCKS5 upstream
  ├─ сервер, порт, логин, пароль
  └─ проверка CONNECT и сохранение секрета
             │
             ▼
Titanium.Web.Proxy 8.0.9 — loopback-only HTTP bridge
  ├─ HTTP/HTTPS upstream: Basic credentials; HTTPS-сайты через CONNECT
  ├─ HTTPS upstream: certificate-validated TLS relay к заданному proxy
  ├─ SOCKS5 upstream: RFC 1929 credentials и удалённое разрешение hostname
  ├─ все варианты подключаются к user proxy только через private loopback relay
  ├─ TLS decryption = false; никакой root-сертификат не устанавливается
  └─ HTTP/HTTPS destination routes указывают на один upstream, без auto-detect/fallback
             ▲
             │ единственный разрешённый proxy для каждой вкладки
             │
Android: System WebView + AndroidX ProxyController
Windows: WebView2 с фиксированным proxy до инициализации environment
UI/core: .NET MAUI 10
```

**Зачем нужен bridge:** движок браузера не отправляет SOCKS5 username/password как требует upstream. Браузер видит только локальный HTTP proxy без пользовательского пароля; bridge отдельно аутентифицируется на выбранном upstream. Секреты не помещаются в URL, browser arguments, JavaScript, `localStorage` или логи.

### Платформенные детали

- **Android:** до создания первой вкладки применить AndroidX WebKit `ProxyController` с одним правилом на loopback bridge и вызвать `removeImplicitRules()`. Не добавлять `addDirect()` и bypass. При отсутствии `PROXY_OVERRIDE` оставить только экран ошибки/настройки. Настройка относится ко всем WebView процесса приложения.
- **Аутентификация MVP:** HTTP- и HTTPS-proxy — username/password через Basic; HTTP `CONNECT` используется для HTTPS-сайтов. Для `https://` к самому upstream отдельный loopback TLS-relay устанавливает TLS с проверкой имени и доверенной цепочки сертификата; ошибка сертификата означает fail-closed, отключить проверку нельзя. SOCKS5 — username/password по RFC 1929; из-за реализации Titanium.Web.Proxy 8.0.9 учётные данные SOCKS5 ограничены ASCII и 255 знаками на поле. Digest, NTLM и другие auth-механизмы не входят в 0.0.1. Учётные данные к обычному HTTP-proxy не шифруются на участке до proxy; на недоверенной сети предпочтителен HTTPS-proxy.
- **Windows:** до первого WebView2 задать один `--proxy-server=http://127.0.0.1:<port>` и `--proxy-bypass-list=<-loopback>`; не добавлять `direct://`, PAC или исключения для целей. Proxy-параметры нельзя надёжно менять в уже созданной среде — смена профиля требует закрыть приложение и открыть его снова. Поведение обязательного proxy и loopback на WebView2 — release gate.
- **Bridge:** `ExplicitProxyEndPoint` слушает только `IPAddress.Loopback` с `decryptSsl:false`; `UpStreamHttpProxy` и `UpStreamHttpsProxy` указывают на private loopback relay, а не на host/port сайта или пользовательского upstream. Relay принимает только loopback-клиентов и открывает соединение только к заданному пользователем host/port; для HTTPS-proxy он добавляет TLS с проверкой сертификата, для HTTP/SOCKS5 пропускает байты неизменно. Не вызывать `SetAsSystemHttpProxy`, `SetAsSystemHttpsProxy`, установку root-сертификата или `ProxyServer.Start()` с `changeSystemProxySettings:true` (вызов `Start` должен явно передавать `false`). Это конфигурационные инварианты, которые необходимо доказать интеграционными тестами.
- **Framework:** .NET MAUI 10 — общий UI/core, Android System WebView и Windows WebView2. Решение предварительное до CI restore/build и target-device proof-of-concept.
- **JavaScript/UDP:** JavaScript выключен в 0.0.1 как временная защита от page-script WebRTC/UDP. Статические сайты работают, но сайты, требующие JavaScript, и WebSocket недоступны. Не включать JavaScript без packet-capture теста на каждом движке/семействе устройств.
- **Движки:** WebView2 Runtime должен быть установлен на Windows x86/x64/ARM64; версии Android System WebView проверяются на физических устройствах.

## Обязательные правила fail-closed

1. Настройка proxy обязательна при первом запуске; пока проверка не прошла, URL bar и вкладки не создаются.
2. Browser engine получает только `http://127.0.0.1:<случайный-порт>` bridge. Bridge слушает только loopback, принимает входящие соединения только с loopback, не запускает PAC и не принимает команды `DIRECT`.
3. В bridge нет маршрута прямого `dial(target)`: единственное исходящее соединение — к сохранённому proxy-серверу.
4. Не добавлять direct fallback, bypass-list, system proxy auto-detect/WPAD или «открыть напрямую при ошибке». Не удаётся применить proxy — вкладки заблокированы.
5. Не допускать прямой навигации по `file:`, `content:`, `intent:`, `javascript:` и внешним приложениям. Разрешённые внешние схемы в MVP — только `http:` и `https:`.
6. Android: удалить implicit bypass правила. Windows: отдельно проверить implicit loopback bypass. Проверить запросы к localhost, link-local и IP-литералам: они не должны выходить с устройства в обход bridge.
7. SOCKS5: передавать доменное имя прокси в SOCKS5 CONNECT; не делать локальный DNS lookup целевого сайта. HTTP proxy получает исходный hostname/CONNECT authority. Не посылать `Proxy-Authorization` origin-сайту.
8. В 0.0.1 JavaScript выключен на обоих движках, поэтому страничный WebRTC недоступен. Перед включением JavaScript нужно доказать packet capture-тестом, что WebRTC/UDP и другие альтернативные сетевые каналы не выходят напрямую.
9. Секреты хранить в Android Keystore / Windows Credential Manager или эквивалентном системном secure storage. В JS/UI передавать секрет только при сохранении/проверке; статус, диагностика и аналитика содержат только тип/хост/порт и `hasCredentials`.
10. Все вкладки принадлежат одному proxy-environment. При смене профиля закрыть/пересоздать все вкладки и проверить, что старые соединения не продолжают работать напрямую.

## Минимум первой версии (MVP)

### Экраны и функции

- Обязательный экран подключения при первом запуске и после очистки/повреждения профиля. При последующих запусках — сначала проверить сохранённый proxy; если проверка не проходит, не восстанавливать вкладки и показать экран настройки/ошибки.
- Выбор HTTP, HTTPS или SOCKS5; поля host, port, username, password; показать/скрыть пароль. Для HTTPS-proxy требуется корректный сертификат; HTTP proxy передаёт Basic credentials без TLS.
- Кнопки «Проверить» и «Сохранить и открыть». Ошибка теста не даёт продолжить.
- Хранение одного активного proxy-профиля в системном хранилище секретов.
- Браузерная панель: URL/search bar, назад, вперёд, перезагрузка, новая/закрыть вкладку, список вкладок.
- Визуальный индикатор состояния `Прокси подключён` и понятная error page при недоступном/отвергнутом прокси.
- Все вкладки и их обычные HTTP(S)-подресурсы проходят через один bridge.

### Не включать в MVP

- Режим «без прокси», автоматический выбор по доменам, PAC и bypass-list.
- Расширения, облачная синхронизация, ротация прокси, несколько одновременных proxy-профилей.
- VPN/системная маршрутизация всего устройства.
- WebRTC/UDP и выполнение JavaScript; выключенный JavaScript — ограничение 0.0.1 до прохождения сетевых leak-тестов.
- Сложную историю/закладки/аккаунты; добавить после проверки основного сетевого инварианта.
- Системный download manager: в MVP не передавать URL внешнему downloader. Если скачивание не идёт через тот же proxy bridge, операцию нужно запретить; встроенную загрузку можно добавить позже с отдельным тестом маршрута.

## Платформы и сборки

- **Android:** минимум `arm64-v8a` и `armeabi-v7a`; дополнительно `x86_64` и `x86` для эмуляторов/совместимости. В Android ABI терминах «ARM» — 32-bit ARMv7 и 64-bit ARM64.
- **Windows:** отдельные сборки `x86` (i686), `x64` (x86_64) и `ARM64` (Windows on Arm). «Windows ARM» здесь означает ARM64; 32-bit Windows on ARM не берём как целевую архитектуру без отдельного требования.
- На Windows проверить наличие/установку WebView2 Runtime на каждой архитектуре. Если выбран CEF, отдельно учесть значительно больший installer и план обновления Chromium.

## Приёмочные проверки

1. HTTP proxy с Basic auth: proxy принимает верные credentials; неверные credentials дают ошибку. `Proxy-Authorization` отсутствует на origin-сервере.
2. HTTPS proxy: пройти проверку с доверенным сертификатом и credentials; при недоверенном сертификате, неверном имени или остановке TLS upstream — ошибка и ноль direct-запросов к origin.
3. SOCKS5 с обязательным username/password (RFC 1929); сайт видит egress IP SOCKS5, а DNS hostname сайта не появляется в локальном resolver.
4. Открыть две вкладки одновременно; обе должны использовать один egress proxy. Проверить HTTPS-страницу, redirect, iframe, изображения и CSS. JavaScript/WebSocket должны оставаться выключены; скачивание блокируется без передачи URL системному downloader.
5. Остановить proxy/bridge после запуска. Все новые запросы завершаются ошибкой; тестовый origin не получает ни одного direct request.
6. Проверить localhost, `127.0.0.1`, `::1`, link-local и `file:`; браузер не должен открывать их direct route.
7. Проверить, что JavaScript выключен и страница не может создать WebRTC соединение; перед будущим включением JavaScript повторить тест с packet capture для UDP/WebRTC.
8. Если Android WebView не поддерживает override, приложение не создаёт вкладку и не очищает proxy-настройку до выхода.
9. Повторить smoke test на Android arm64/armv7 и Windows x86/x64/ARM64.

## Порядок реализации

1. Создать MAUI 10 проект, закрепить зависимости и завести CI build matrix.
2. Реализовать loopback bridge и mock HTTP/HTTPS/SOCKS5 upstream tests; проверить неверные credentials, отказ TLS-сертификата и остановку upstream.
3. Добавить обязательную настройку профиля, secure storage и CONNECT health-check.
4. Добавить Android/Windows proxy configurators и browser shell; WebView создаётся только после успешной настройки маршрута.
5. Пройти no-direct, DNS, loopback, WebRTC-disabled и credential leak-тесты на реальных устройствах.
6. Только после зелёного этапа 5 собирать и маркировать pre-release 0.0.1 для всех ABI/RID.

## Открытый риск

Особенно внимательно проверить Windows WebView2. Стек выбран предварительно, но `proxy-server`/`proxy-bypass-list` должны быть проверены на реальном WebView2 Runtime: остановленный upstream обязан дать ошибку, а не запрос к origin; localhost/link-local должны идти в configured proxy. Если проверка не проходит — сменить Windows host, а не ослаблять требование fail-closed. До прохождения этого spike Windows-сборка не считается pre-release.

## Технические ссылки

- [AndroidX ProxyController](https://developer.android.com/reference/androidx/webkit/ProxyController)
- [AndroidX ProxyConfig.Builder — `removeImplicitRules`, bypass и proxy rules](https://developer.android.com/reference/androidx/webkit/ProxyConfig.Builder)
- [Microsoft: WebView2 browser flags и `AdditionalBrowserArguments`](https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/webview-features-flags)
- [Microsoft: WebView2 BasicAuthenticationRequested; `Uri` указывает на proxy для proxy challenge](https://learn.microsoft.com/en-us/microsoft-edge/webview2/reference/winrt/microsoft_web_webview2_core/corewebview2basicauthenticationrequestedeventargs?view=webview2-winrt-1.0.2957.106)
- [Chromium: implicit proxy bypass, `<-loopback>`, proxy fallback и SOCKS5](https://chromium.googlesource.com/chromium/src/+/HEAD/net/docs/proxy.md)
- [Tauri Android: сборка arm64, armv7, i686, x86_64](https://v2.tauri.app/distribute/google-play/)
- [Tauri Windows: x86 и ARM64 targets](https://v2.tauri.app/distribute/windows-installer/)
- [Flutter: supported platform matrix](https://docs.flutter.dev/reference/supported-platforms)
