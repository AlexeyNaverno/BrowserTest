# OnlyProxyBrowser

An in-app Android and Windows browser prototype with a mandatory user-supplied HTTP, HTTPS or SOCKS5 proxy and fail-closed routing. It must never fall back to a direct connection or change the operating system's proxy/VPN settings.

## Status

The repository contains the proxy research, MVP specification, profile validator, a .NET MAUI application skeleton, a loopback bridge and unit-test foundations. GitHub Actions run [46727757299](https://github.com/AlexeyNaverno/BrowserTest/actions/runs/46727757299) passed the Node/.NET tests and published engineering builds for all configured Android ABIs and Windows RIDs. These CI builds are not signed release packages and do not replace target-device integration and network-leak tests, so **a verified 0.0.1 pre-release is not ready yet**. This sandbox has Node.js but no .NET SDK, JDK, Android SDK/ADB or Windows SDK.

## Project documents

- [Proxy extension research](docs/PROXY-EXTENSION-RESEARCH.md)
- [MVP architecture and security requirements](docs/MVP-SPEC.md)
- [Implementation plan and phase gates](docs/IMPLEMENTATION-PLAN.md)

## Selected implementation direction

- .NET MAUI 10 shared app for Android and Windows.
- Android System WebView with AndroidX `ProxyController`; Windows WebView2 with a fixed loopback proxy set before browser initialization.
- A loopback-only bridge using Titanium.Web.Proxy 8.0.9, configured with exactly one HTTP, HTTPS or SOCKS5 upstream and no TLS interception. The bridge dials upstreams through a private loopback relay; HTTPS-proxy transport uses certificate-validating TLS.
- Android ABIs: `arm64-v8a`, `armeabi-v7a`, `x86_64`, `x86`. Windows RIDs: x86, x64 and ARM64.
- JavaScript, external schemes and OS downloads are disabled in pre-release 0.0.1 until network leak tests prove those paths safe.

These are implementation decisions, not yet device-verified guarantees. See the plan for acceptance gates.

## Existing validation foundation

`src/proxy-profile.mjs` validates HTTP/HTTPS/SOCKS5 profile data and formats a redacted endpoint. It does not store secrets, start the bridge or configure a WebView.

```sh
npm test
```

The native app and proxy bridge must also pass their .NET unit/integration tests and platform-specific network tests before release.
