import React, { useState } from 'react';
import { shortcutLabel } from '../../../shared/helpers/platform';
import type { AgentSkill } from '../../../types/api';
import {
  buildOutgoingPrompt,
  COMPOSER_DEFAULT_HEIGHT,
  COMPOSER_MAX_HEIGHT,
  COMPOSER_MIN_HEIGHT
} from '../composerText';
import { useImageAttachments } from '../hooks/useImageAttachments';
import { ComposerAttachments } from './ComposerAttachments';
import { ComposerResizeHandle } from './ComposerResizeHandle';
import { ComposerToolbar, type ComposerToolbarProps } from './ComposerToolbar';
import { MentionMenu } from './MentionMenu';
import { nextPickerValue } from '../permissionModes';
import { findActionCommand, type ActionCommandName, type ComposerCommand } from '../slashCommands/registry';
import { SlashCommandMenu } from '../slashCommands/SlashCommandMenu';
import { useSlashMenu } from '../slashCommands/useSlashMenu';

export interface ChatComposerProps extends Omit<ComposerToolbarProps, 'canSend' | 'onSend' | 'onToggleMenu'> {
  prompt: string;
  onPromptChange: (next: string | ((prev: string) => string)) => void;
  showMenu: boolean;
  onShowMenuChange: (show: boolean) => void;
  activeFilePath: string | null;
  skills: AgentSkill[];
  /** Entries of the `/` menu (app actions, prompt commands, skills). */
  commands: ComposerCommand[];
  /** Runs an app command (`/clear`, `/compact`, ...) instead of sending a message. */
  onRunAction: (name: ActionCommandName, args: string) => void;
  onSend: (prompt: string, attachedFiles: string[]) => void;
}

/** Chat input: draft text, attachments, the @ / slash menu and the model / mode toolbar. */
export const ChatComposer: React.FC<ChatComposerProps> = ({
  prompt,
  onPromptChange,
  showMenu,
  onShowMenuChange,
  activeFilePath,
  skills,
  commands,
  onRunAction,
  onSend,
  ...toolbar
}) => {
  const [attachedFiles, setAttachedFiles] = useState<string[]>([]);
  const [composerHeight, setComposerHeight] = useState<number>(COMPOSER_DEFAULT_HEIGHT);
  const { pastedImages, onDrop, onPaste, removeImage, clearImages } = useImageAttachments();

  const slashMenu = useSlashMenu({
    prompt,
    commands,
    onPromptChange,
    onRunAction: (name) => onRunAction(name, '')
  });

  const handleSend = () => {
    const action = pastedImages.length === 0 ? findActionCommand(prompt) : null;
    if (action) {
      onPromptChange('');
      onRunAction(action.name, action.args);
      return;
    }
    // Prompt commands (/review, custom files) and unknown /words are sent as typed; the backend expands commands.
    const outgoing = buildOutgoingPrompt(prompt, pastedImages);
    if (outgoing === null) return;
    onSend(outgoing, attachedFiles);
    onPromptChange('');
    setAttachedFiles([]);
    clearImages();
    onShowMenuChange(false);
  };

  return (
    <div className="composer-outer">
      {slashMenu.open && <SlashCommandMenu menu={slashMenu} />}
      {showMenu && (
        <MentionMenu
          activeFilePath={activeFilePath}
          skills={skills}
          onAttachFile={(fp) => {
            if (!attachedFiles.includes(fp)) setAttachedFiles((prev) => [...prev, fp]);
            onShowMenuChange(false);
          }}
          onMentionGit={() => {
            onPromptChange((p) => (p.includes('@Git') ? p : `@Git ${p}`));
            onShowMenuChange(false);
          }}
          onUseSkill={(sk) => {
            onPromptChange((p) => `/${sk.slashCommand} ${p}`);
            onShowMenuChange(false);
          }}
          onClose={() => onShowMenuChange(false)}
        />
      )}

      <div className="composer-card" onDragOver={(e) => e.preventDefault()} onDrop={onDrop}>
        <ComposerResizeHandle height={composerHeight} onHeightChange={setComposerHeight} />

        <ComposerAttachments
          attachedFiles={attachedFiles}
          pastedImages={pastedImages}
          onRemoveFile={(f) => setAttachedFiles((prev) => prev.filter((x) => x !== f))}
          onRemoveImage={removeImage}
        />

        <textarea
          className="composer-textarea"
          style={{
            height: composerHeight,
            minHeight: COMPOSER_MIN_HEIGHT,
            maxHeight: COMPOSER_MAX_HEIGHT,
            resize: 'none'
          }}
          placeholder={`Ask anything, @ to mention, / for actions (${shortcutLabel('Ctrl+V')} ile görsel yapıştır)`}
          aria-label="Agent'a mesaj yaz"
          aria-autocomplete="list"
          aria-controls={slashMenu.open ? slashMenu.listboxId : undefined}
          aria-activedescendant={slashMenu.open ? slashMenu.optionId(slashMenu.activeIndex) : undefined}
          value={prompt}
          onChange={(e) => onPromptChange(e.target.value)}
          onPaste={onPaste}
          onKeyDown={(e) => {
            if (slashMenu.handleKeyDown(e)) return;
            if (e.key === 'Tab' && e.shiftKey && !e.altKey && !e.ctrlKey && !e.metaKey) {
              // Claude Code style: Shift+Tab cycles Sor → Düzenlemeleri kabul et → Otomatik → Plan.
              e.preventDefault();
              toolbar.onSelectPermission(nextPickerValue(toolbar.permissionValue));
              return;
            }
            if (e.key === 'Enter' && !e.shiftKey) {
              e.preventDefault();
              handleSend();
            }
          }}
        />

        <ComposerToolbar
          {...toolbar}
          canSend={Boolean(prompt.trim())}
          onSend={handleSend}
          onToggleMenu={() => onShowMenuChange(!showMenu)}
        />
      </div>
    </div>
  );
};
