import { render, screen } from '@testing-library/react';
import { describe, expect, it, vi } from 'vitest';

const host = vi.hoisted(() => ({ platform: 'windows' as 'windows' | 'mac' | 'linux' }));
vi.mock('../../../shared/helpers/platform', async (importOriginal) => {
  const actual = await importOriginal<typeof import('../../../shared/helpers/platform')>();
  return { ...actual, terminalLabels: () => actual.terminalLabels(host.platform) };
});

/** Loads the panel (and the terminal store behind it) fresh, as if the app had started on `platform`. */
async function renderOn(platform: typeof host.platform) {
  host.platform = platform;
  vi.resetModules();
  const { TerminalPanel } = await import('./TerminalPanel');
  return render(<TerminalPanel onSelectText={() => {}} />);
}

describe('TerminalPanel', () => {
  it('shows no PowerShell wording on macOS', async () => {
    const { container } = await renderOn('mac');

    expect(container.textContent).toContain('EsCode Integrated Terminal (terminal 1)');
    expect(container.textContent).not.toMatch(/powershell|PS>/i);
    expect(screen.getByRole('textbox').getAttribute('placeholder')).not.toMatch(/powershell/i);
  });

  it('keeps the PowerShell wording on Windows', async () => {
    const { container } = await renderOn('windows');

    expect(container.textContent).toContain('EsCode Integrated PowerShell Terminal (powershell 1)');
    expect(container.textContent).toContain('PS>');
    expect(screen.getByRole('textbox').getAttribute('placeholder')).toContain('PowerShell');
  });
});
