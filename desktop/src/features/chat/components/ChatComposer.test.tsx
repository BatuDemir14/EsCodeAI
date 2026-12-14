import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import React, { useState } from 'react';
import { describe, expect, it, vi } from 'vitest';
import { makeMode, makeModel, makeProvider, makeSkill } from '../../../test/factories';
import { buildCommandList } from '../slashCommands/registry';
import { ChatComposer, type ChatComposerProps } from './ChatComposer';

const MENU_TITLE = 'BAĞLAM & AKSİYONLAR (@ / /)';

function setup(overrides: Partial<ChatComposerProps> = {}) {
  const onSend = vi.fn();
  const onStop = vi.fn();
  const onRunAction = vi.fn();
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
    return (
      <ChatComposer
        prompt={prompt}
        onPromptChange={setPrompt}
        showMenu={showMenu}
        onShowMenuChange={setShowMenu}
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
  return { onSend, onStop, onRunAction, textarea, user: userEvent.setup() };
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
});
