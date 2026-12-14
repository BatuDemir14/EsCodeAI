import type { ITheme } from '@xterm/xterm';

/** ANSI palettes that stay readable on the app's dark and light surfaces. */
const DARK_ANSI: ITheme = {
  black: '#1e2536',
  red: '#f85149',
  green: '#3fb950',
  yellow: '#d29922',
  blue: '#4f8cff',
  magenta: '#a371f7',
  cyan: '#39c5cf',
  white: '#c9d1d9',
  brightBlack: '#69768c',
  brightRed: '#ff7b72',
  brightGreen: '#56d364',
  brightYellow: '#e3b341',
  brightBlue: '#79a8ff',
  brightMagenta: '#bc8cff',
  brightCyan: '#56d4dd',
  brightWhite: '#f0f6fc'
};

const LIGHT_ANSI: ITheme = {
  black: '#1a202c',
  red: '#c5221f',
  green: '#1a7f37',
  yellow: '#9a6700',
  blue: '#2563eb',
  magenta: '#8250df',
  cyan: '#1b7c83',
  white: '#6e7781',
  brightBlack: '#57606a',
  brightRed: '#a40e26',
  brightGreen: '#2da44e',
  brightYellow: '#bf8700',
  brightBlue: '#1d4ed8',
  brightMagenta: '#a475f9',
  brightCyan: '#3192aa',
  brightWhite: '#8c959f'
};

/**
 * xterm colours taken from the app's theme tokens (`readToken` returns the value of a CSS custom property),
 * so the terminal follows the dark / light setting.
 */
export function buildXtermTheme(readToken: (name: string) => string, light: boolean): ITheme {
  const token = (name: string, fallback: string) => readToken(name).trim() || fallback;
  const background = token('--bg-surface', light ? '#ffffff' : '#131722');
  return {
    ...(light ? LIGHT_ANSI : DARK_ANSI),
    background,
    foreground: token('--text-primary', light ? '#1a202c' : '#e6edf3'),
    cursor: token('--accent', light ? '#2563eb' : '#4f8cff'),
    cursorAccent: background,
    selectionBackground: token('--bg-active', light ? '#dae2f1' : '#2b3650')
  };
}

/** Theme for a terminal mounted at `element`: reads the tokens of the nearest `[data-theme]` ancestor. */
export function xtermThemeFor(element: Element): ITheme {
  const themed = element.closest('[data-theme]');
  const style = getComputedStyle(themed ?? element);
  return buildXtermTheme((name) => style.getPropertyValue(name), themed?.getAttribute('data-theme') === 'light');
}
