import { render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import React, { useState } from 'react';
import { describe, expect, it, vi } from 'vitest';
import { makeMode, makeModel, makeProvider, makeSkill } from '../../../test/factories';
import { buildCommandList } from '../slashCommands/registry';
import { ChatComposer } from './ChatComposer';

function setup() {
  const onSend = vi.fn();
  const onRunAction = vi.fn();
  const skills = [makeSkill({ slashCommand: 'explain', name: 'Explain code' })];
  const commands = buildCommandList(
    [
      { name: 'fix-tests', description: 'Testleri düzelt', source: 'workspace', acceptsArguments: true },
      { name: 'init', description: 'AGENTS.md taslağı', source: 'builtin', acceptsArguments: true },
      { name: 'review', description: 'Değişiklikleri incele', source: 'builtin', acceptsArguments: true }
    ],
    skills
  );
  const Harness: React.FC = () => {
    const [prompt, setPrompt] = useState('');
    const [showMenu, setShowMenu] = useState(false);
    return (
      <ChatComposer
        prompt={prompt}
        onPromptChange={setPrompt}
        showMenu={showMenu}
        onShowMenuChange={setShowMenu}
        permissionValue="ask"
        onSelectPermission={() => undefined}
        activeFilePath={null}
        skills={skills}
        commands={commands}
        onRunAction={onRunAction}
        onSend={onSend}
        providers={[makeProvider({ id: 'local', models: [makeModel('gemma')] })]}
        selectedProviderId="local"
        selectedModelId="gemma"
        onSelectModel={() => undefined}
        modes={[makeMode('agent', 'Agent')]}
        selectedModeId="agent"
        onSelectMode={() => undefined}
        thinkingLevel="off"
        onSelectThinking={() => undefined}
        thinkingUnsupported={false}
        onOpenModelStudio={() => undefined}
        isStreaming={false}
        onStop={() => undefined}
      />
    );
  };
  render(<Harness />);
  const textarea = screen.getByRole('textbox', { name: "Agent'a mesaj yaz" });
  return { onSend, onRunAction, textarea, user: userEvent.setup() };
}

const optionNames = () =>
  within(screen.getByRole('listbox', { name: 'Komutlar' }))
    .getAllByRole('option')
    .map((o) => o.querySelector('.slash-menu-name')?.textContent?.split(' ')[0]);

describe('ChatComposer slash command menu', () => {
  it('opens on / with every command and closes once the name is complete', async () => {
    const { textarea, user } = setup();
    expect(screen.queryByRole('listbox')).not.toBeInTheDocument();

    await user.type(textarea, '/');

    expect(optionNames()).toEqual([
      '/clear',
      '/compact',
      '/model',
      '/mode',
      '/index',
      '/help',
      '/fix-tests',
      '/init',
      '/review',
      '/explain'
    ]);
    expect(textarea).toHaveAttribute('aria-controls', screen.getByRole('listbox').id);
    // Every option names where the command comes from.
    expect(screen.getByRole('option', { name: /\/fix-tests.*proje/ })).toBeInTheDocument();
    expect(screen.getByRole('option', { name: /\/review.*yerleşik/ })).toBeInTheDocument();
    expect(screen.getByRole('option', { name: /\/explain.*skill/ })).toBeInTheDocument();

    await user.type(textarea, 'review ');
    expect(screen.queryByRole('listbox')).not.toBeInTheDocument();
  });

  it('filters by what is typed: name prefixes first, then name or description matches', async () => {
    const { textarea, user } = setup();

    await user.type(textarea, '/mo');
    expect(optionNames()).toEqual(['/model', '/mode']);

    await user.clear(textarea);
    await user.type(textarea, '/test');
    expect(optionNames()).toEqual(['/fix-tests']);

    await user.clear(textarea);
    await user.type(textarea, '/zzz');
    expect(screen.queryByRole('listbox')).not.toBeInTheDocument();
  });

  it('moves the highlight with the arrow keys and announces it through aria-activedescendant', async () => {
    const { textarea, user } = setup();
    await user.type(textarea, '/mo');
    const options = () => screen.getAllByRole('option');

    expect(options()[0]).toHaveAttribute('aria-selected', 'true');
    expect(textarea).toHaveAttribute('aria-activedescendant', options()[0].id);

    await user.keyboard('{ArrowDown}');
    expect(options()[1]).toHaveAttribute('aria-selected', 'true');
    expect(textarea).toHaveAttribute('aria-activedescendant', options()[1].id);

    await user.keyboard('{ArrowDown}');
    expect(options()[0]).toHaveAttribute('aria-selected', 'true');

    await user.keyboard('{ArrowUp}');
    expect(options()[1]).toHaveAttribute('aria-selected', 'true');
  });

  it('Tab completes the highlighted command and the message is then sent as typed', async () => {
    const { onSend, textarea, user } = setup();

    await user.type(textarea, '/fix');
    await user.keyboard('{Tab}');
    expect(textarea).toHaveValue('/fix-tests ');
    expect(screen.queryByRole('listbox')).not.toBeInTheDocument();

    await user.type(textarea, 'the api{Enter}');
    expect(onSend).toHaveBeenCalledExactlyOnceWith('/fix-tests the api', []);
  });

  it('Enter runs an app command without arguments instead of sending a message', async () => {
    const { onSend, onRunAction, textarea, user } = setup();

    await user.type(textarea, '/cle{Enter}');

    expect(onRunAction).toHaveBeenCalledExactlyOnceWith('clear', '');
    expect(onSend).not.toHaveBeenCalled();
    expect(textarea).toHaveValue('');
  });

  it('Enter on a command that takes arguments completes it', async () => {
    const { onSend, textarea, user } = setup();

    await user.type(textarea, '/mode{Enter}');

    expect(textarea).toHaveValue('/model ');
    expect(onSend).not.toHaveBeenCalled();
  });

  it('a typed app command with arguments runs the action', async () => {
    const { onSend, onRunAction, textarea, user } = setup();

    await user.type(textarea, '/mode plan');
    await user.keyboard('{Enter}');

    expect(onRunAction).toHaveBeenCalledExactlyOnceWith('mode', 'plan');
    expect(onSend).not.toHaveBeenCalled();
  });

  it('Escape closes the menu and an unknown /word is sent as normal text', async () => {
    const { onSend, onRunAction, textarea, user } = setup();

    await user.type(textarea, '/');
    await user.keyboard('{Escape}');
    expect(screen.queryByRole('listbox')).not.toBeInTheDocument();

    await user.type(textarea, 'tmp/notes is a folder{Enter}');
    expect(onSend).toHaveBeenCalledExactlyOnceWith('/tmp/notes is a folder', []);
    expect(onRunAction).not.toHaveBeenCalled();
  });

  it('a click picks an option', async () => {
    const { textarea, user } = setup();

    await user.type(textarea, '/');
    await user.click(screen.getByRole('option', { name: /\/review/ }));

    expect(textarea).toHaveValue('/review ');
  });
});
