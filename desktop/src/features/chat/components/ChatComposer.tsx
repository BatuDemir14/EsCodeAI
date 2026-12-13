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

export interface ChatComposerProps extends Omit<ComposerToolbarProps, 'canSend' | 'onSend' | 'onToggleMenu'> {
  prompt: string;
  onPromptChange: (next: string | ((prev: string) => string)) => void;
  showMenu: boolean;
  onShowMenuChange: (show: boolean) => void;
  activeFilePath: string | null;
  skills: AgentSkill[];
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
  onSend,
  ...toolbar
}) => {
  const [attachedFiles, setAttachedFiles] = useState<string[]>([]);
  const [composerHeight, setComposerHeight] = useState<number>(COMPOSER_DEFAULT_HEIGHT);
  const { pastedImages, onDrop, onPaste, removeImage, clearImages } = useImageAttachments();

  const handleSend = () => {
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
          value={prompt}
          onChange={(e) => onPromptChange(e.target.value)}
          onPaste={onPaste}
          onKeyDown={(e) => {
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
