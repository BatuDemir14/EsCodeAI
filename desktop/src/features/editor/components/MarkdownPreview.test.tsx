import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { resetStores } from '../../../test/resetStores';
import { useEditorStore } from '../store';
import { EditorPane } from './EditorPane';

vi.mock('./MonacoViewport', () => ({
  default: ({ activeFile }: { activeFile: { relativePath: string } | null }) => (
    <div data-testid="monaco-viewport">{activeFile?.relativePath}</div>
  )
}));
vi.mock('../../terminal/components/BottomDock', () => ({ BottomDock: () => null }));

const PLAN = [
  '# Implementation Plan: Todo uygulaması',
  '',
  'Status: Draft - awaiting approval',
  '',
  '---',
  '',
  '## Build & Terminal Verification Steps',
  '',
  '1. `npm install` çalıştır',
  '2. **Testleri** çalıştır',
  '',
  '```bash',
  'npm test',
  '```',
  '',
  '## Execution tracking',
  '',
  '- [ ] Complete the approved tasks',
  '- [x] Review the final changes'
].join('\n');

function openFile(relativePath: string, content: string) {
  useEditorStore.setState({
    openFiles: [{ relativePath, content, savedContent: content }],
    activeFilePath: relativePath
  });
}

beforeEach(() => {
  vi.restoreAllMocks();
  resetStores();
});

describe('EditorPane with a Markdown plan', () => {
  it('opens a plan file rendered by default, not as plain text', async () => {
    openFile('plans/plan-20261215-ab12cd34.md', PLAN);

    render(<EditorPane />);

    const preview = await screen.findByTestId('markdown-preview');
    expect(screen.queryByTestId('monaco-viewport')).not.toBeInTheDocument();
    expect(screen.getByRole('heading', { level: 1, name: /Implementation Plan: Todo uygulaması/ })).toBeVisible();
    expect(screen.getByRole('heading', { level: 2, name: 'Build & Terminal Verification Steps' })).toBeVisible();
    expect(preview.querySelector('ol')?.children).toHaveLength(2);
    expect(preview.querySelector('hr')).not.toBeNull();
    expect(screen.getByText('Testleri').tagName).toBe('STRONG');
    // Code fences are shown open in a document, with no "Apply" (nothing to apply them to).
    expect(screen.getByText('npm test')).toBeVisible();
    expect(screen.queryByRole('button', { name: 'Apply' })).not.toBeInTheDocument();
    expect(screen.getByRole('checkbox', { name: 'Yapılacak' })).not.toBeChecked();
    expect(screen.getByRole('checkbox', { name: 'Tamamlandı' })).toBeChecked();
    expect(screen.getByRole('button', { name: /Önizleme/ })).toHaveAttribute('aria-pressed', 'true');
    expect(screen.getByRole('button', { name: /Agent modunda uygula/ })).toBeInTheDocument();
  });

  it('switches to the Monaco source view and back', async () => {
    openFile('plans\\plan-1.md', PLAN);
    render(<EditorPane />);

    await userEvent.click(screen.getByRole('button', { name: /Kaynak/ }));
    expect(await screen.findByTestId('monaco-viewport')).toHaveTextContent('plans\\plan-1.md');
    expect(screen.queryByTestId('markdown-preview')).not.toBeInTheDocument();

    await userEvent.click(screen.getByRole('button', { name: /Önizleme/ }));
    expect(screen.getByTestId('markdown-preview')).toBeInTheDocument();
  });

  it('opens other Markdown files as source, with the preview one click away', async () => {
    openFile('README.md', '# Proje\n\nAçıklama');
    render(<EditorPane />);

    expect(await screen.findByTestId('monaco-viewport')).toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: /Önizleme/ }));
    expect(screen.getByRole('heading', { level: 1, name: 'Proje' })).toBeVisible();
  });

  it('shows no Markdown toggle for other files', async () => {
    openFile('src/app.ts', 'export {}');
    render(<EditorPane />);

    expect(await screen.findByTestId('monaco-viewport')).toBeInTheDocument();
    expect(screen.queryByRole('group', { name: 'Markdown görünümü' })).not.toBeInTheDocument();
  });

  it('never turns file content into markup (scripts and HTML stay text)', async () => {
    const hostile =
      '# Başlık\n\n<script>window.__pwned = true</script>\n\n<img src="x" onerror="window.__pwned = true">';
    openFile('plans/evil.md', hostile);
    render(<EditorPane />);

    const preview = await screen.findByTestId('markdown-preview');
    expect(preview.querySelector('script')).toBeNull();
    expect(preview.querySelector('img')).toBeNull();
    expect(preview).toHaveTextContent('<script>window.__pwned = true</script>');
    expect((window as { __pwned?: boolean }).__pwned).toBeUndefined();
  });
});
