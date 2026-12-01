const SUPPORTED_SCHEMES = new Set(["http", "https", "socks5"]);
const CONTROL_CHARS = /[\u0000-\u001f\u007f]/u;

/**
 * Validate and normalize user-entered upstream proxy settings.
 *
 * Credentials remain separate from the endpoint by design. Callers should send
 * them directly to the native secure store / proxy bridge and must not put
 * them in a URL, browser command line, log, or renderer-side persistent store.
 *
 * @param {unknown} input
 * @returns {{ ok: true, value: ProxyProfile } | { ok: false, errors: string[] }}
 * @typedef {Object} ProxyProfile
 * @property {"http"|"https"|"socks5"} scheme
 * @property {string} host Host without a scheme or port; IPv6 is unbracketed.
 * @property {number} port
 * @property {{ username: string, password: string } | null} credentials
 */
export function validateProxyProfile(input) {
  if (!input || typeof input !== "object" || Array.isArray(input)) {
    return { ok: false, errors: ["Настройки прокси должны быть объектом."] };
  }

  const errors = [];
  const scheme = typeof input.scheme === "string" ? input.scheme.trim().toLowerCase() : "";
  if (!SUPPORTED_SCHEMES.has(scheme)) {
    errors.push("Выберите HTTP, HTTPS или SOCKS5.");
  }

  const hostResult = normalizeHost(input.host);
  if (!hostResult.ok) errors.push(hostResult.error);

  const portResult = normalizePort(input.port);
  if (!portResult.ok) errors.push(portResult.error);

  const usernameResult = normalizeCredential(input.username, "Логин", 256);
  const passwordResult = normalizeCredential(input.password, "Пароль", 1024);
  if (!usernameResult.ok) errors.push(usernameResult.error);
  if (!passwordResult.ok) errors.push(passwordResult.error);

  const username = usernameResult.ok ? usernameResult.value : "";
  const password = passwordResult.ok ? passwordResult.value : "";
  if ((username === "") !== (password === "")) {
    errors.push("Укажите и логин, и пароль либо оставьте оба поля пустыми.");
  }
  if ((scheme === "http" || scheme === "https") && username.includes(":")) {
    errors.push("Логин HTTP-proxy не должен содержать двоеточие.");
  }
  if (
    scheme === "socks5" && username !== "" &&
    (username.length > 255 || password.length > 255 || /[^\x00-\x7f]/u.test(username) || /[^\x00-\x7f]/u.test(password))
  ) {
    errors.push("Для SOCKS5 логин и пароль должны быть ASCII-символами длиной не более 255 знаков.");
  }

  if (errors.length > 0) return { ok: false, errors };

  return {
    ok: true,
    value: Object.freeze({
      scheme,
      host: hostResult.value,
      port: portResult.value,
      credentials: username === "" ? null : Object.freeze({ username, password }),
    }),
  };
}

/** Return a safe summary suitable for status UI and diagnostics. */
export function redactProxyProfile(profile) {
  if (!profile || !SUPPORTED_SCHEMES.has(profile.scheme)) {
    throw new TypeError("Expected a validated proxy profile.");
  }

  return Object.freeze({
    scheme: profile.scheme,
    host: profile.host,
    port: profile.port,
    hasCredentials: profile.credentials !== null,
  });
}

/**
 * Format the address only. Never add user info here; credentials must be sent
 * to the native proxy bridge out-of-band.
 */
export function formatProxyAddress(profile) {
  if (!profile || !SUPPORTED_SCHEMES.has(profile.scheme)) {
    throw new TypeError("Expected a validated proxy profile.");
  }

  const host = profile.host.includes(":") ? `[${profile.host}]` : profile.host;
  return `${profile.scheme}://${host}:${profile.port}`;
}

function normalizeHost(rawHost) {
  if (typeof rawHost !== "string") {
    return { ok: false, error: "Укажите адрес прокси." };
  }

  const raw = rawHost.trim();
  if (!raw) return { ok: false, error: "Укажите адрес прокси." };
  if (
    CONTROL_CHARS.test(raw) ||
    /\s/u.test(raw) ||
    /[\\/@?#]/u.test(raw) ||
    raw.includes("://")
  ) {
    return { ok: false, error: "Введите только имя хоста или IP-адрес, без схемы, порта и учётных данных." };
  }

  let candidate = raw;
  let isIPv6 = false;
  if (candidate.startsWith("[") || candidate.endsWith("]")) {
    if (!(candidate.startsWith("[") && candidate.endsWith("]"))) {
      return { ok: false, error: "Некорректная запись IPv6-адреса." };
    }
    candidate = candidate.slice(1, -1);
    isIPv6 = true;
  } else if (candidate.includes(":")) {
    // A colon is only accepted for an IPv6 literal; ports belong in the port field.
    isIPv6 = true;
  }

  if (!candidate || candidate.includes("[") || candidate.includes("]") || candidate.includes("%")) {
    return { ok: false, error: "Некорректный адрес прокси." };
  }

  try {
    if (isIPv6) {
      const parsed = new URL(`http://[${candidate}]/`);
      const hostname = parsed.hostname;
      if (!hostname.startsWith("[") || !hostname.endsWith("]")) throw new Error("invalid IPv6");
      return { ok: true, value: hostname.slice(1, -1).toLowerCase() };
    }

    const parsed = new URL(`http://${candidate}/`);
    if (parsed.username || parsed.password || parsed.port || parsed.pathname !== "/" || parsed.search || parsed.hash) {
      throw new Error("not a bare hostname");
    }

    const hostname = parsed.hostname.toLowerCase().replace(/\.$/u, "");
    if (!hostname || hostname.length > 253) throw new Error("invalid hostname");

    const labels = hostname.split(".");
    if (labels.some((label) => !/^[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?$/u.test(label))) {
      throw new Error("invalid DNS label");
    }

    // WHATWG URL parsing accepts non-canonical IPv4 forms (for example 127.1).
    // Reject them instead of silently changing the address the user entered.
    if (/^[0-9.]+$/u.test(candidate) && !isCanonicalIPv4(candidate)) {
      throw new Error("non-canonical IPv4");
    }

    return { ok: true, value: hostname };
  } catch {
    return { ok: false, error: "Введите корректное имя хоста, IPv4 или IPv6 без порта." };
  }
}

function normalizePort(rawPort) {
  if (typeof rawPort !== "number" && typeof rawPort !== "string") {
    return { ok: false, error: "Укажите порт от 1 до 65535." };
  }

  const text = String(rawPort).trim();
  if (!/^\d{1,5}$/u.test(text)) return { ok: false, error: "Порт должен быть целым числом от 1 до 65535." };

  const value = Number(text);
  if (!Number.isSafeInteger(value) || value < 1 || value > 65535) {
    return { ok: false, error: "Порт должен быть от 1 до 65535." };
  }

  return { ok: true, value };
}

function normalizeCredential(raw, label, maxLength) {
  if (raw === undefined || raw === null) return { ok: true, value: "" };
  if (typeof raw !== "string") return { ok: false, error: `${label}: ожидается текстовое значение.` };
  if (raw.length > maxLength) return { ok: false, error: `${label}: слишком длинное значение.` };
  if (CONTROL_CHARS.test(raw)) return { ok: false, error: `${label}: недопустимые управляющие символы.` };
  return { ok: true, value: raw };
}

function isCanonicalIPv4(host) {
  const parts = host.split(".");
  return parts.length === 4 && parts.every((part) => {
    if (!/^\d{1,3}$/u.test(part)) return false;
    if (part.length > 1 && part.startsWith("0")) return false;
    const number = Number(part);
    return number >= 0 && number <= 255;
  });
}
