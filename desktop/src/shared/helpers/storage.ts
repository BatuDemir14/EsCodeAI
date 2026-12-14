/** Reads and parses a JSON value from localStorage; returns `fallback` when missing or malformed. */
export function readJson<T>(key: string, fallback: T): T {
  try {
    const raw = localStorage.getItem(key);
    if (raw === null) return fallback;
    return JSON.parse(raw) as T;
  } catch {
    return fallback;
  }
}

/** Serialises a value into localStorage; storage failures (quota, private mode) are ignored. */
export function writeJson(key: string, value: unknown): void {
  try {
    localStorage.setItem(key, JSON.stringify(value));
  } catch {
    // storage unavailable: persistence is best-effort
  }
}
