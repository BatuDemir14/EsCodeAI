import { describe, expect, it } from 'vitest';
import { buildXtermTheme, xtermThemeFor } from './xtermTheme';

describe('buildXtermTheme', () => {
  it("uses the app's theme tokens", () => {
    const tokens: Record<string, string> = {
      '--bg-surface': ' #101010 ',
      '--text-primary': '#fafafa',
      '--accent': '#ff00ff',
      '--bg-active': '#333333'
    };
    const theme = buildXtermTheme((name) => tokens[name] ?? '', false);
    expect(theme).toMatchObject({
      background: '#101010',
      foreground: '#fafafa',
      cursor: '#ff00ff',
      cursorAccent: '#101010',
      selectionBackground: '#333333'
    });
  });

  it('falls back to the dark or light palette when a token is missing', () => {
    expect(buildXtermTheme(() => '', false)).toMatchObject({ background: '#131722', foreground: '#e6edf3' });
    expect(buildXtermTheme(() => '', true)).toMatchObject({ background: '#ffffff', foreground: '#1a202c' });
    expect(buildXtermTheme(() => '', true).red).not.toBe(buildXtermTheme(() => '', false).red);
  });
});

describe('xtermThemeFor', () => {
  it('reads the nearest themed ancestor', () => {
    document.body.innerHTML = '<div data-theme="light" style="--bg-surface: #fefefe"><div id="host"></div></div>';
    const theme = xtermThemeFor(document.getElementById('host')!);
    expect(theme.background).toBe('#fefefe');
    expect(theme.foreground).toBe('#1a202c');
  });
});
