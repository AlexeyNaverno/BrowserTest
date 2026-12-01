# Исследование proxy-расширений для OnlyProxyBrowser

Дата проверки: **1 декабря 2026**.

## Короткий вывод

Расширения хорошо решают **управление** прокси: профили, быстрый выбор, URL-правила/PAC, тест/индикация состояния, импорт и экспорт. Они не заменяют сетевые возможности движка. В частности, Chromium не поддерживает username/password-аутентификацию SOCKS5; одно только расширение не может исправить это ограничение.

Для OnlyProxyBrowser разумно взять UX-паттерны расширений, но не встраивать их как обязательную часть MVP. Браузеру нужен собственный fail-closed сетевой слой, общий для всех вкладок.

## Что изучено

| Решение | Что полезно перенять | Ограничение для OnlyProxyBrowser |
|---|---|---|
| **FoxyProxy** | Именованные профили, явный выбор режима, правила по URL и исключения, понятный индикатор активного прокси. | В справке FoxyProxy прямо указано: HTTP/HTTPS-аутентификация работает в Chrome и Firefox, SOCKS5-аутентификация — только в Firefox. Режимы «по шаблонам» могут оставлять несопоставленный трафик прямым — для нашего MVP это недопустимо. |
| **ZeroOmega / SwitchyOmega** | Профили, быстрое переключение, PAC/автоматические правила, импорт/экспорт. Это хорошая модель настроек, но не самостоятельный браузерный движок. | В Chromium ограничения SOCKS5-аутентификации остаются; профиль расширения сам по себе не гарантирует fail-closed. |
| **Proxy Helper** | Простой экран с типом, хостом, портом и аутентификацией; отдельные профили и настройка прокси браузера, а не всей системы. | Расширение использует Chrome Proxy API и обработчик HTTP-авторизации. Оно не добавляет Chromium отсутствующую SOCKS5 username/password-аутентификацию. |
| **Firefox WebExtensions proxy API** | Наиболее полный пример: `proxy.onRequest` может выбирать HTTP/HTTPS/SOCKS5, а SOCKS5-профиль может содержать логин и пароль. | Это API Firefox, а не общий API Chromium/WebView. Для OnlyProxyBrowser на Android и Windows всё равно потребуется платформенный слой. |

## Подтверждённые сетевые факты

1. **Chromium/Chrome:** SOCKS5 принимает адрес и порт, но не поддерживает методы SOCKS5-аутентификации. Chrome отправляет имя целевого хоста на разрешение через SOCKS5-прокси; SOCKS5 используется для TCP-based URL requests, не для UDP relay.
2. **Firefox:** объект `proxy.ProxyInfo` документирует `username` и `password` для SOCKS5. Для HTTP/HTTPS-аутентификации используется `webRequest.onAuthRequired`; MDN отмечает, что этот обработчик не вызывается для SOCKS-аутентификации.
3. **HTTP proxy:** расширения могут отвечать на HTTP `407 Proxy Authentication Required`, но это не равнозначно SOCKS5 RFC 1929.
4. **Fail-closed:** у типичных расширений есть `Direct`, bypass-list, PAC и/или правила по доменам. Для обычного proxy-switcher это полезно; для OnlyProxyBrowser это опасные режимы: одна ошибка правила может отправить запрос напрямую.

## Решение для продукта

- Перенять у расширений **форму профиля**: тип, хост, порт, логин, пароль; позже — имена профилей и импорт/экспорт.
- В первой версии оставить **один обязательный профиль** и явную кнопку «Проверить прокси».
- Не добавлять `Direct`, PAC, bypass-list, авто-переключение и прокси по URL в MVP.
- Поддержать HTTP/HTTPS proxy и SOCKS5 с логином/паролем через собственный локальный authenticated-proxy bridge. Браузерный движок подключается только к bridge, а bridge — только к сохранённому upstream proxy.
- При ошибке proxy не подменять маршрут прямым подключением, а показывать ошибку в браузере.

## Источники

- [Chrome Extensions: Proxy API](https://developer.chrome.com/docs/extensions/reference/api/proxy)
- [Chromium: Proxy support in Chrome](https://chromium.googlesource.com/chromium/src/+/HEAD/net/docs/proxy.md)
- [FoxyProxy: встроенная справка](https://foxyproxy.github.io/browser-extension/src/content/help.html)
- [ZeroOmega: репозиторий](https://github.com/zero-peak/ZeroOmega)
- [Proxy Helper: исходный код и README](https://github.com/henices/Chrome-proxy-helper)
- [MDN: proxy.ProxyInfo](https://developer.mozilla.org/en-US/docs/Mozilla/Add-ons/WebExtensions/API/proxy/ProxyInfo)
- [MDN: webRequest.onAuthRequired](https://developer.mozilla.org/en-US/docs/Mozilla/Add-ons/WebExtensions/API/webRequest/onAuthRequired)
