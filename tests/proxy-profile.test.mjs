import test from "node:test";
import assert from "node:assert/strict";
import {
  formatProxyAddress,
  redactProxyProfile,
  validateProxyProfile,
} from "../src/proxy-profile.mjs";

function profile(overrides = {}) {
  return {
    scheme: "http",
    host: "proxy.example.com",
    port: "8080",
    username: "alice",
    password: "secret",
    ...overrides,
  };
}

test("normalizes a credentialed HTTP proxy and keeps secrets out of address formatting", () => {
  const result = validateProxyProfile(profile());
  assert.equal(result.ok, true);
  if (!result.ok) return;

  assert.deepEqual(result.value, {
    scheme: "http",
    host: "proxy.example.com",
    port: 8080,
    credentials: { username: "alice", password: "secret" },
  });
  assert.equal(formatProxyAddress(result.value), "http://proxy.example.com:8080");
  assert.deepEqual(redactProxyProfile(result.value), {
    scheme: "http",
    host: "proxy.example.com",
    port: 8080,
    hasCredentials: true,
  });
  assert.equal(JSON.stringify(redactProxyProfile(result.value)).includes("secret"), false);
});

test("accepts unauthenticated HTTP, HTTPS and SOCKS5 profiles", () => {
  const http = validateProxyProfile(profile({ scheme: "HTTP", username: "", password: "" }));
  assert.equal(http.ok, true);
  if (http.ok) assert.equal(http.value.credentials, null);

  const https = validateProxyProfile(profile({ scheme: "HTTPS", username: "", password: "", port: 8443 }));
  assert.equal(https.ok, true);
  if (https.ok) {
    assert.equal(https.value.scheme, "https");
    assert.equal(formatProxyAddress(https.value), "https://proxy.example.com:8443");
  }

  const socks = validateProxyProfile(profile({
    scheme: "SOCKS5",
    host: "2001:db8::1",
    port: 1080,
    username: "",
    password: "",
  }));
  assert.equal(socks.ok, true);
  if (socks.ok) {
    assert.equal(socks.value.host, "2001:db8::1");
    assert.equal(formatProxyAddress(socks.value), "socks5://[2001:db8::1]:1080");
  }
});

test("canonicalizes bracketed IPv6 and internationalized DNS hostnames", () => {
  const ipv6 = validateProxyProfile(profile({ host: "[2001:DB8::1]" }));
  assert.equal(ipv6.ok, true);
  if (ipv6.ok) assert.equal(ipv6.value.host, "2001:db8::1");

  const idn = validateProxyProfile(profile({ host: "прокси.example" }));
  assert.equal(idn.ok, true);
  if (idn.ok) assert.match(idn.value.host, /^xn--/u);
});

test("rejects schemes, credentials, paths, and embedded ports in the host field", () => {
  for (const host of [
    "http://proxy.example.com",
    "alice:secret@proxy.example.com",
    "proxy.example.com:8080",
    "proxy.example.com/path",
    "proxy.example.com?x=1",
    "proxy..example.com",
    "127.1",
    "bad host",
  ]) {
    const result = validateProxyProfile(profile({ host }));
    assert.equal(result.ok, false, `expected host to be rejected: ${host}`);
  }
});

test("rejects unsupported protocols and invalid ports", () => {
  assert.equal(validateProxyProfile(profile({ scheme: "socks4" })).ok, false);
  assert.equal(validateProxyProfile(profile({ scheme: "direct" })).ok, false);
  for (const port of [0, -1, 65536, "80.5", "0x50", "abc", "123456"]) {
    assert.equal(validateProxyProfile(profile({ port })).ok, false, `expected port to be rejected: ${port}`);
  }
});

test("requires credentials as a pair and rejects control characters", () => {
  assert.equal(validateProxyProfile(profile({ username: "alice", password: "" })).ok, false);
  assert.equal(validateProxyProfile(profile({ username: "", password: "secret" })).ok, false);
  assert.equal(validateProxyProfile(profile({ username: "alice\r\nProxy-Authorization: x", password: "secret" })).ok, false);
  assert.equal(validateProxyProfile(profile({ username: "alice", password: "secret\n" })).ok, false);
  assert.equal(validateProxyProfile(profile({ username: "alice:admin", password: "secret" })).ok, false);
  assert.equal(validateProxyProfile(profile({ scheme: "socks5", username: "пользователь", password: "secret" })).ok, false);
  assert.equal(validateProxyProfile(profile({ scheme: "socks5", username: "alice", password: "p".repeat(256) })).ok, false);
});

test("does not silently accept non-object or array input", () => {
  assert.equal(validateProxyProfile(null).ok, false);
  assert.equal(validateProxyProfile(["http", "proxy", 80]).ok, false);
});
