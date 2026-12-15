import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { apiClient } from '../../../services/apiClient';
import { makeChange, makeRepo } from '../../../test/factories';
import { resetStores } from '../../../test/resetStores';
import type { GitStashEntry } from '../../../types/gitStash';
import { useWorkspaceStore } from '../../explorer/store';
import { useGitErrorStore } from '../errorStore';
import { GitChangeLists } from './GitChangeLists';
import { GitErrorDialog } from './GitErrorDialog';

const ok = { success: true, output: '' };
let refresh: ReturnType<typeof vi.fn>;
let stashes: GitStashEntry[];

const repo = makeRepo('api', {
  changes: [
    makeChange('staged.ts', { isStaged: true, indexStatus: 'M', workTreeStatus: ' ', displayStatus: 'M' }),
    makeChange('a.ts'),
    makeChange('b.ts'),
    makeChange('c.ts'),
    makeChange('new.txt', { indexStatus: '?', workTreeStatus: '?', displayStatus: '??' })
  ]
});

function renderLists() {
  return render(
    <>
      <GitChangeLists repo={repo} />
      <GitErrorDialog />
    </>
  );
}

const changes = () => within(screen.getByRole('listbox', { name: 'CHANGES' }));
const row = (name: string) => screen.getAllByRole('option').find((o) => o.textContent?.includes(name))!;

beforeEach(() => {
  vi.restoreAllMocks();
  resetStores();
  refresh = vi.fn().mockResolvedValue(undefined);
  stashes = [];
  useWorkspaceStore.setState({ workspacePath: '/ws/api', refresh });
  vi.spyOn(apiClient, 'gitStashList').mockImplementation(async () => stashes);
});

describe('GitChangeLists bulk actions', () => {
  it('section headers show counts; Stage All, Unstage All act on the whole repository', async () => {
    const stageAll = vi.spyOn(apiClient, 'gitStageAll').mockResolvedValue(undefined as never);
    const unstageAll = vi.spyOn(apiClient, 'gitUnstageAll').mockResolvedValue(ok);
    renderLists();

    expect(screen.getByText('STAGED CHANGES (1)')).toBeInTheDocument();
    expect(screen.getByText('CHANGES (4)')).toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: "Tümünü stage'le" }));
    await userEvent.click(screen.getByRole('button', { name: 'Tümünü unstage et' }));

    expect(stageAll).toHaveBeenCalledExactlyOnceWith('/ws/api');
    expect(unstageAll).toHaveBeenCalledExactlyOnceWith('/ws/api');
  });

  it('Discard All asks first and deletes untracked files only after the IRREVERSIBLE box is ticked', async () => {
    const discard = vi.spyOn(apiClient, 'gitDiscardPaths').mockResolvedValue(ok);
    renderLists();

    await userEvent.click(screen.getByRole('button', { name: 'Tüm değişiklikleri geri al' }));
    const dialog = screen.getByRole('alertdialog');
    expect(dialog).toHaveTextContent('TÜM değişiklikler (4 dosya) geri alınsın mı?');
    expect(dialog).toHaveTextContent('GERİ ALINAMAZ');
    expect(within(dialog).getByRole('list', { name: 'İzlenmeyen dosyalar' })).toHaveTextContent('new.txt');
    // Focus starts on "Vazgeç": Enter alone never discards.
    expect(within(dialog).getByRole('button', { name: 'Vazgeç' })).toHaveFocus();

    await userEvent.click(within(dialog).getByRole('button', { name: '3 dosyayı geri al' }));
    expect(discard).toHaveBeenLastCalledWith('/ws/api', ['a.ts', 'b.ts', 'c.ts'], false);
    expect(screen.queryByRole('alertdialog')).not.toBeInTheDocument();

    await userEvent.click(screen.getByRole('button', { name: 'Tüm değişiklikleri geri al' }));
    await userEvent.click(screen.getByRole('checkbox', { name: /İzlenmeyen 1 dosyayı da kalıcı olarak sil/ }));
    await userEvent.click(screen.getByRole('button', { name: '4 dosyayı geri al / sil' }));
    expect(discard).toHaveBeenLastCalledWith('/ws/api', ['a.ts', 'b.ts', 'c.ts', 'new.txt'], true);
  });

  it('an untracked file alone cannot be discarded until deleting it is confirmed', async () => {
    renderLists();
    await userEvent.click(within(row('new.txt')).getByRole('button', { name: 'Discard changes' }));
    expect(screen.getByRole('button', { name: '0 dosyayı geri al' })).toBeDisabled();
    await userEvent.keyboard('{Escape}');
    expect(screen.queryByRole('alertdialog')).not.toBeInTheDocument();
  });

  it('click, Ctrl/Cmd+click and Shift+click select rows; the selection bar stages, unstages and stashes them', async () => {
    const stagePaths = vi.spyOn(apiClient, 'gitStagePaths').mockResolvedValue(ok);
    const stashPaths = vi.spyOn(apiClient, 'gitStashPaths').mockResolvedValue(ok);
    vi.spyOn(apiClient, 'getGitBaseFile').mockResolvedValue({ content: '' });
    vi.spyOn(apiClient, 'readFile').mockResolvedValue({ content: '' } as never);
    renderLists();

    fireEvent.click(row('a.ts'));
    fireEvent.click(row('c.ts'), { shiftKey: true });
    expect(
      changes()
        .getAllByRole('option', { selected: true })
        .map((o) => o.textContent)
    ).toEqual(['Ma.ts', 'Mb.ts', 'Mc.ts']);
    fireEvent.click(row('b.ts'), { metaKey: true });
    fireEvent.click(row('staged.ts'), { ctrlKey: true });

    const bar = within(screen.getByRole('toolbar', { name: 'Seçili dosyalar' }));
    expect(bar.getByText('3 dosya seçili')).toBeInTheDocument();
    await userEvent.click(bar.getByRole('button', { name: "Seçilenleri stage'le" }));
    expect(stagePaths).toHaveBeenCalledExactlyOnceWith('/ws/api', ['a.ts', 'c.ts']);

    await userEvent.click(bar.getByRole('button', { name: "Seçilenleri stash'le" }));
    const name = screen.getByRole('textbox', { name: 'Stash adı' });
    await userEvent.clear(name);
    await userEvent.type(name, 'yarım iş{Enter}');
    expect(stashPaths).toHaveBeenCalledExactlyOnceWith('/ws/api', ['staged.ts', 'a.ts', 'c.ts'], 'yarım iş');
  });

  it('an inline action on a selected row applies to the whole selection of its list', async () => {
    const stagePaths = vi.spyOn(apiClient, 'gitStagePaths').mockResolvedValue(ok);
    renderLists();
    fireEvent.click(row('a.ts'), { ctrlKey: true });
    fireEvent.click(row('b.ts'), { ctrlKey: true });

    await userEvent.click(within(row('b.ts')).getByRole('button', { name: 'Stage' }));
    expect(stagePaths).toHaveBeenCalledExactlyOnceWith('/ws/api', ['a.ts', 'b.ts']);
  });

  it('keyboard: Space toggles the selection, Enter opens the diff, arrows move between files', async () => {
    const base = vi.spyOn(apiClient, 'getGitBaseFile').mockResolvedValue({ content: '' });
    vi.spyOn(apiClient, 'readFile').mockResolvedValue({ content: '' } as never);
    renderLists();

    row('a.ts').focus();
    await userEvent.keyboard(' ');
    expect(row('a.ts')).toHaveAttribute('aria-selected', 'true');
    await userEvent.keyboard('{ArrowDown}');
    expect(row('b.ts')).toHaveFocus();
    await userEvent.keyboard(' ');
    expect(screen.getByText('2 dosya seçili')).toBeInTheDocument();
    await userEvent.keyboard('{Enter}');
    expect(base).toHaveBeenCalledWith('/ws/api', 'b.ts', false);
  });

  it('the context menu opens files and diffs, stages, discards, stashes and copies paths', async () => {
    const stage = vi.spyOn(apiClient, 'gitStage').mockResolvedValue(undefined as never);
    const base = vi.spyOn(apiClient, 'getGitBaseFile').mockResolvedValue({ content: '' });
    const writeText = vi.fn().mockResolvedValue(undefined);
    Object.defineProperty(navigator, 'clipboard', { value: { writeText }, configurable: true });
    renderLists();

    fireEvent.contextMenu(row('b.ts'), { clientX: 10, clientY: 20 });
    let menu = within(screen.getByRole('menu', { name: 'b.ts' }));
    expect(menu.getByRole('menuitem', { name: 'Dosyayı aç' })).toHaveFocus();
    await userEvent.click(menu.getByRole('menuitem', { name: 'Değişiklikleri aç' }));
    expect(base).toHaveBeenCalledWith('/ws/api', 'b.ts', false);
    expect(screen.queryByRole('menu')).not.toBeInTheDocument();

    fireEvent.contextMenu(row('b.ts'));
    await userEvent.click(screen.getByRole('menuitem', { name: "Stage'le" }));
    expect(stage).toHaveBeenCalledExactlyOnceWith('/ws/api', 'b.ts');

    fireEvent.contextMenu(row('b.ts'));
    await userEvent.click(screen.getByRole('menuitem', { name: 'Yolu kopyala' }));
    expect(writeText).toHaveBeenLastCalledWith('/ws/api/b.ts');

    // Shift+F10 opens it from the keyboard; on a staged file it offers Unstage and no Discard; Escape closes it.
    row('staged.ts').focus();
    await userEvent.keyboard('{Shift>}{F10}{/Shift}');
    menu = within(screen.getByRole('menu', { name: 'staged.ts' }));
    expect(menu.getByRole('menuitem', { name: 'Unstage et' })).toBeInTheDocument();
    expect(menu.queryByRole('menuitem', { name: /geri al/ })).not.toBeInTheDocument();
    await userEvent.keyboard('{Escape}');
    expect(screen.queryByRole('menu')).not.toBeInTheDocument();

    fireEvent.contextMenu(row('a.ts'));
    await userEvent.click(screen.getByRole('menuitem', { name: 'Değişiklikleri geri al…' }));
    expect(screen.getByRole('alertdialog')).toHaveTextContent("'a.ts' dosyasındaki değişiklikler geri alınsın mı?");
  });

  it('lists every stash with Apply, Pop and Drop (Drop asks first)', async () => {
    stashes = [
      { ref: 'stash@{0}', index: 0, message: 'yeni', branch: 'main', relativeDate: '2 minutes ago' },
      { ref: 'stash@{1}', index: 1, message: 'eski', branch: 'feature/x', relativeDate: '3 days ago' }
    ];
    const apply = vi.spyOn(apiClient, 'gitStashApply').mockResolvedValue(ok);
    const pop = vi.spyOn(apiClient, 'gitStashPopRef').mockResolvedValue(ok);
    const drop = vi.spyOn(apiClient, 'gitStashDrop').mockResolvedValue(ok);
    renderLists();

    expect(await screen.findByText("STASH'LER (2)")).toBeInTheDocument();
    expect(screen.getByText('stash@{1} · feature/x · 3 days ago')).toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: "stash@{1} stash'ini uygula" }));
    await userEvent.click(screen.getByRole('button', { name: "stash@{0} stash'ini uygula ve sil" }));
    expect(apply).toHaveBeenCalledExactlyOnceWith('/ws/api', 'stash@{1}');
    expect(pop).toHaveBeenCalledExactlyOnceWith('/ws/api', 'stash@{0}');

    await userEvent.click(screen.getByRole('button', { name: "stash@{1} stash'ini sil" }));
    expect(screen.getByRole('alertdialog')).toHaveTextContent('GERİ ALINAMAZ');
    await userEvent.click(screen.getByRole('button', { name: "Stash'i sil" }));
    expect(drop).toHaveBeenCalledExactlyOnceWith('/ws/api', 'stash@{1}');

    await userEvent.click(screen.getByRole('button', { name: /STASH'LER/ }));
    expect(screen.queryByText('eski')).not.toBeInTheDocument();
  });

  it('a long git error is shown in full in a dialog', async () => {
    const long = 'error: The following untracked working tree files would be overwritten:\n\tnew.txt\nAborting';
    vi.spyOn(apiClient, 'gitStagePaths').mockRejectedValue(new Error(long));
    renderLists();
    fireEvent.click(row('a.ts'), { ctrlKey: true });
    fireEvent.click(row('b.ts'), { ctrlKey: true });

    await userEvent.click(screen.getByRole('button', { name: "Seçilenleri stage'le" }));

    await waitFor(() => expect(screen.getByRole('alertdialog', { name: 'Stage hatası' })).toBeInTheDocument());
    expect(screen.getByRole('alertdialog')).toHaveTextContent('new.txt');
    await userEvent.click(screen.getByRole('button', { name: 'Tamam' }));
    expect(useGitErrorStore.getState().error).toBeNull();
  });
});
