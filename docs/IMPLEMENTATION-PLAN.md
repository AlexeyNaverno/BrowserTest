# OnlyProxyBrowser — implementation plan and decision log

Date: **1 December 2026**

Target milestone: **pre-release 0.0.1**

## Current status

- Requirements and proxy-extension research are documented in [`PROXY-EXTENSION-RESEARCH.md`](./PROXY-EXTENSION-RESEARCH.md) and [`MVP-SPEC.md`](./MVP-SPEC.md).
- The JavaScript profile validator is implemented and has 7 passing tests.
- The app/runtime stack is now selected provisionally; native code and target-device verification are still in progress.
- **There is no compiled Android APK or Windows package yet.** This workspace currently has Node.js but no .NET SDK, Java/JDK, Android SDK/ADB, or Windows SDK. The build plan therefore includes reproducible GitHub Actions jobs; CI must actually complete before binaries can be called ready.

## Architecture decisions

### Shared app and UI

Use **.NET MAUI 10** with a C# application targeting Android and Windows. This is the smallest single-app stack found in the research that can cover the requested matrix without excluding Windows x86.

### Browser engines and routing

- **Android:** Android System WebView, with AndroidX WebKit `ProxyController` applied before a WebView is created. The override contains exactly one HTTP loopback-bridge rule and calls `removeImplicitRules()`; it must not add a direct rule or bypass list.
- **Windows:** Microsoft Edge WebView2, initialized only after the loopback bridge is running. Its Chromium environment gets one `--proxy-server=http://127.0.0.1:<port>` entry and `--proxy-bypass-list=<-loopback>` so loopback destinations do not silently skip the bridge. No `direct://`, PAC, or system proxy configuration is allowed. This remains a release gate: prove behavior on the actual WebView2 runtime, including proxy-down failure and loopback targets.
- **Shared bridge:** pin the stable `Titanium.Web.Proxy` NuGet package at **8.0.9**. Configure the user's proxy as the only upstream for both HTTP and HTTPS destination traffic; use its `Http` or `Socks5` upstream type, with remote DNS for SOCKS5. Titanium always connects to a private loopback byte relay, which alone dials the selected upstream; HTTPS-proxy profiles use certificate-validated TLS, while HTTP/SOCKS5 bytes pass through unchanged. This also avoids Titanium's same-host proxy shortcut ever dialing a website directly. Create the local explicit endpoint on `127.0.0.1` only, with TLS decryption disabled. Do not call the library's certificate-trust or system-proxy APIs, and explicitly call `ProxyServer.Start(changeSystemProxySettings: false)` to avoid clearing stale OS settings. The library's broad feature set is not the security guarantee: our configuration and integration tests must prove that every failure stays on the chosen upstream.
- **Credentials:** keep username/password out of proxy URLs, browser arguments, page JavaScript and logs. Store the profile through MAUI `SecureStorage`; verify the platform backing store on Android and Windows as part of the release check.

### Conservative 0.0.1 browser policy

JavaScript is **disabled** in the initial pre-release. It prevents page scripts from creating WebRTC/UDP egress channels while the browser-control APIs are proven on physical devices. Static HTTP(S) pages and forms can still work; modern sites that require JavaScript will not. Do not enable JavaScript later unless the platform-level WebRTC/UDP controls pass a packet-capture test on every engine/ABI family. Downloads and external URI schemes are blocked in 0.0.1 rather than handed to OS downloaders or other apps.

### Target matrix (working defaults)

| Platform | Minimum OS | Build targets |
| --- | --- | --- |
| Android | API 24 | `arm64-v8a`, `armeabi-v7a`, `x86_64`, `x86` |
| Windows | Windows 10 build 17763 | x86, x64, ARM64 |

“Windows ARM” means **ARM64** for this milestone. 32-bit Windows on ARM is not included unless explicitly requested.

## Phases and exit gates

### Phase 0 — requirements and research (complete)

- Compare proxy extensions and native browser proxy APIs.
- Record fail-closed, credential, DNS, WebRTC, download and platform requirements.
- Keep the validator tests green.

### Phase 1 — native foundation (in progress)

- Create the MAUI 10 app and shared core library.
- Pin dependencies, version metadata and supported ABI/RID matrix.
- Add a CI build path for Android and Windows.
- Exit gate: restore and compile the app on CI for at least one Android and one Windows target.

### Phase 2 — bridge and routing proof

- Start a loopback-only bridge with a single configured HTTP, HTTPS or SOCKS5 upstream.
- Test Basic credentials for HTTP/HTTPS, trusted and rejected upstream TLS certificates, and SOCKS5 RFC 1929 credentials using local mock proxy servers.
- Prove remote DNS for SOCKS5, no MITM certificate installation, no OS proxy-setting changes, and no direct-origin connection when upstream authentication, CONNECT or transport fails.
- Exit gate: integration tests show the mock origin receives zero direct connections when the upstream proxy is down or rejects the request.

### Phase 3 — secure setup and startup gate

- Add first-run setup, validation, proxy connectivity check and secure profile storage.
- On startup, verify the saved profile before creating any WebView. On failure, show setup/error only; never restore a web page.
- Exit gate: storage failure, invalid credentials, unsupported Android WebView, or bridge failure leaves the browser view uncreated.

### Phase 4 — browser shell

- Add URL/search input, back/forward/reload, tabs and proxy status.
- Allow only `http:` and `https:` navigations. Block `file:`, `content:`, `intent:`, external-app handoff and OS downloads.
- Keep JavaScript disabled for 0.0.1.
- Exit gate: every tab and redirect uses the same configured bridge; closing/reconfiguring cannot leave a live direct-capable tab.

### Phase 5 — network/security acceptance

- Exercise HTTP and HTTPS pages through HTTP, HTTPS and SOCKS5 upstreams, redirects, frames, static resources, simultaneous tabs, localhost/link-local destinations, DNS behavior, invalid credentials, bad upstream TLS certificates, proxy shutdown, and WebView startup ordering.
- Capture network traffic on actual Android and Windows test systems. Confirm no direct origin, DNS, WebRTC/UDP or QUIC egress from browser content. Confirm no system proxy/VPN settings are changed.
- Exit gate: all required leak/fail-closed tests pass. A successful compile alone is not sufficient.

### Phase 6 — pre-release 0.0.1

- Build signed test APKs for all four Android ABIs and Windows x86/x64/ARM64 artifacts on CI.
- Package checksums, a known-limitations note and a test report with the artifacts.
- Mark as a pre-release only after Phase 5 passes. CI artifacts built without those tests must be labelled **engineering builds**, not a verified browser pre-release.

## Build and release status

The local environment cannot compile native targets today. CI configuration is part of the work, but its results still need to be run and inspected. Do not publish a source tree, a green Node validator test, or an unsigned/unverified app as “compiled and accepted 0.0.1.”
