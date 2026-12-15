/** The last N suggestions, keyed by file and the text around the cursor (least recently used is dropped). */
export class CompletionCache {
  private readonly entries = new Map<string, string>();

  constructor(private readonly capacity = 20) {}

  static key(filePath: string, prefix: string, suffix: string): string {
    return `${filePath}\u0000${prefix}\u0000${suffix}`;
  }

  get(key: string): string | undefined {
    const value = this.entries.get(key);
    if (value !== undefined) {
      this.entries.delete(key);
      this.entries.set(key, value);
    }
    return value;
  }

  set(key: string, value: string): void {
    this.entries.delete(key);
    this.entries.set(key, value);
    while (this.entries.size > this.capacity) {
      const oldest = this.entries.keys().next().value;
      if (oldest === undefined) break;
      this.entries.delete(oldest);
    }
  }

  get size(): number {
    return this.entries.size;
  }
}
