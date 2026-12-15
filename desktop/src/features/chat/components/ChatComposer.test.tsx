import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import React, { useState } from 'react';
import { describe, expect, it, vi } from 'vitest';
import { makeMode, makeModel, makeProvider, makeSkill } from '../../../test/factories';
import type { PermissionPickerValue } from '../permissionModes';
import { buildCommandList } from '../slashCommands/registry';
import { ChatComposer, type ChatComposerProps } from './ChatComposer';

const MENU_TITLE = 'BAĞLAM & AKSİYONLAR (@ / /)';

function setup(overrides: Partial<ChatComposerProps> = {}) {
  const onSend = vi.fn();
  const onStop = vi.fn();
  const onRunAction = vi.fn();
  const onSelectPermission = vi.fn();
  const skills = [makeSkill({ slashCommand: 'review', name: 'Code Review' })];
  const commands = buildCommandList(
    [
      { name: 'fix-tests', description: 'Testleri düzelt', source: 'workspace', acceptsArguments: true },
      { name: 'review', description: 'Değişiklikleri incele', source: 'builtin', acceptsArguments: true }
    ],
    skills
  );
  const Harness: React.FC = () => {
    const [prompt, setPrompt] = useState('');
    const [showMenu, setShowMenu] = useState(false);
    const [permission, setPermission] = useState<PermissionPickerValue>('ask');
    return (
      <ChatComposer
        prompt={prompt}
        onPromptChange={setPrompt}
        showMenu={showMenu}
        onShowMenuChange={setShowMenu}
        permissionValue={permission}
        onSelectPermission={(value) => {
          onSelectPermission(value);
          setPermission(value);
        }}
        activeFilePath="src/app.ts"
        skills={skills}
        commands={commands}
        onRunAction={onRunAction}
        onSend={onSend}
        providers={[makeProvider({ id: 'local', models: [makeModel('gemma')] })]}
        selectedProviderId="local"
        selectedModelId="gemma"
        onSelectModel={() => undefined}
        modes={[makeMode('agent', 'Agent'), makeMode('plan', 'Plan')]}
        selectedModeId="agent"
        onSelectMode={() => undefined}
        thinkingLevel="off"
        onSelectThinking={() => undefined}
        thinkingUnsupported={false}
        onOpenModelStudio={() => undefined}
        isStreaming={false}
        onStop={onStop}
        {...overrides}
      />
    );
  };
  render(<Harness />);
  const textarea = screen.getByRole('textbox', { name: "Agent'a mesaj yaz" });
  return { onSend, onStop, onRunAction, onSelectPermission, textarea, user: userEvent.setup() };
}

describe('ChatComposer', () => {
  it('sends the trimmed message with Enter and clears the draft', async () => {
    const { onSend, textarea, user } = setup();

    await user.type(textarea, '  merhaba  {Enter}');

    expect(onSend).toHaveBeenCalledExactlyOnceWith('merhaba', []);
    expect(textarea).toHaveValue('');
  });

  it('sends with the send button', async () => {
    const { onSend, textarea, user } = setup();

    await user.type(textarea, 'build it');
    await user.click(screen.getByRole('button', { name: 'Gönder (Enter)' }));

    expect(onSend).toHaveBeenCalledExactlyOnceWith('build it', []);
  });

  it('does not send an empty or whitespace-only message', async () => {
    const { onSend, textarea, user } = setup();

    expect(screen.getByRole('button', { name: 'Gönder (Enter)' })).toBeDisabled();
    await user.type(textarea, '{Enter}');
    await user.type(textarea, '   {Enter}');

    expect(onSend).not.toHaveBeenCalled();
  });

  it('Shift+Enter inserts a newline instead of sending', async () => {
    const { onSend, textarea, user } = setup();

    await user.type(textarea, 'a{Shift>}{Enter}{/Shift}b');

    expect(onSend).not.toHaveBeenCalled();
    expect(textarea).toHaveValue('a\nb');
  });

  it('opens the @ menu and attaches the active file, which is sent with the message', async () => {
    const { onSend, textarea, user } = setup();
    expect(screen.queryByText(MENU_TITLE)).not.toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: /Bağlam \(@dosya, @Git\)/ }));
    expect(screen.getByText(MENU_TITLE)).toBeInTheDocument();
    expect(screen.getByText('/review · Code Review')).toBeInTheDocument();

    await user.click(screen.getByText('Aktif Dosya: app.ts'));
    expect(screen.queryByText(MENU_TITLE)).not.toBeInTheDocument();
    expect(screen.getByText('@app.ts')).toBeInTheDocument();

    await user.type(textarea, 'explain{Enter}');
    expect(onSend).toHaveBeenCalledExactlyOnceWith('explain', ['src/app.ts']);
  });

  it('the @ menu adds an @Git mention and a /skill command to the draft', async () => {
    const { textarea, user } = setup();
    const openMenu = () => user.click(screen.getByRole('button', { name: /Bağlam \(@dosya, @Git\)/ }));

    await openMenu();
    await user.click(screen.getByText('@Git Değişikliklerini Ekle'));
    expect(textarea).toHaveValue('@Git ');

    await openMenu();
    await user.click(screen.getByText('/review · Code Review'));
    expect(textarea).toHaveValue('/review @Git ');
  });

  it('shows a stop button while streaming', async () => {
    const { onStop, user } = setup({ isStreaming: true });

    await user.click(screen.getByRole('button', { name: 'Durdur (Stop)' }));

    expect(onStop).toHaveBeenCalledTimes(1);
    expect(screen.queryByRole('button', { name: 'Gönder (Enter)' })).not.toBeInTheDocument();
  });

  it('always shows the permission mode, and Shift+Tab cycles Sor → Düzenlemeleri kabul et → Otomatik → Plan → Sor', async () => {
    const { textarea, onSelectPermission, onSend, user } = setup();
    const picker = screen.getByRole('combobox', { name: 'İzin kipi' });
    expect(picker).toHaveValue('ask');
    expect(screen.getByRole('option', { name: 'Sor', selected: true })).toBeInTheDocument();

    await user.click(textarea);
    await user.type(textarea, 'merhaba');
    for (const expected of ['accept_edits', 'auto', 'plan', 'ask']) {
      await user.keyboard('{Shift>}{Tab}{/Shift}');
      expect(picker).toHaveValue(expected);
    }

    expect(onSelectPermission.mock.calls.map((c) => c[0])).toEqual(['accept_edits', 'auto', 'plan', 'ask']);
    // The draft stays as typed, focus stays in the composer and nothing is sent.
    expect(textarea).toHaveValue('merhaba');
    expect(textarea).toHaveFocus();
    expect(onSend).not.toHaveBeenCalled();
  });

  it('the permission picker can also be set directly', async () => {
    const { onSelectPermission, user } = setup();

    await user.selectOptions(screen.getByRole('combobox', { name: 'İzin kipi' }), 'Otomatik');

    expect(onSelectPermission).toHaveBeenCalledExactlyOnceWith('auto');
    expect(screen.getByRole('combobox', { name: 'İzin kipi' }).closest('[data-permission-mode]')).toHaveAttribute(
      'data-permission-mode',
      'auto'
    );
  });

  it('plain Tab is left alone', async () => {
    const { textarea, onSelectPermission, user } = setup();
    await user.click(textarea);

    await user.keyboard('{Tab}');

    expect(onSelectPermission).not.toHaveBeenCalled();
  });
});
