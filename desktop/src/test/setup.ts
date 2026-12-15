import '@testing-library/jest-dom/vitest';
import { afterEach, beforeEach, vi } from 'vitest';
import { cleanup } from '@testing-library/react';

beforeEach(() => {
  // No test may reach a real backend: every request fails unless the test stubs `fetch` itself.
  vi.stubGlobal(
    'fetch',
    vi.fn(async () => {
      throw new TypeError('fetch is not stubbed in this test');
    })
  );
});

afterEach(() => {
  cleanup();
  localStorage.clear();
});
