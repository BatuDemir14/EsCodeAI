import React, { useEffect, useRef } from 'react';
import { AtSign, Paperclip, Sparkles } from 'lucide-react';
import type { AgentSkill } from '../../../types/api';
import { pressable } from '../../../shared/helpers/a11y';
import { useEscapeKey } from '../../../shared/hooks/useEscapeKey';

interface MentionMenuProps {
  activeFilePath: string | null;
  skills: AgentSkill[];
  onAttachFile: (relativePath: string) => void;
  onMentionGit: () => void;
  onUseSkill: (skill: AgentSkill) => void;
  /** Closes the menu: Escape, or a click outside it (except on the button that toggles it). */
  onClose?: () => void;
}

/** Marks the button that opens the menu, so a click on it toggles instead of closing and reopening. */
export const MENTION_TOGGLE_ATTR = 'data-mention-toggle';

/** Popover with context (@file, @Git) and /skill actions for the composer. */
export const MentionMenu: React.FC<MentionMenuProps> = ({
  activeFilePath,
  skills,
  onAttachFile,
  onMentionGit,
  onUseSkill,
  onClose
}) => {
  const ref = useRef<HTMLDivElement>(null);
  useEscapeKey(() => onClose?.(), Boolean(onClose));
  useEffect(() => {
    if (!onClose) return;
    const onDown = (e: MouseEvent) => {
      const target = e.target as Element | null;
      if (!target || ref.current?.contains(target) || target.closest(`[${MENTION_TOGGLE_ATTR}]`)) return;
      onClose();
    };
    document.addEventListener('mousedown', onDown);
    return () => document.removeEventListener('mousedown', onDown);
  }, [onClose]);

  return (
    <div className="composer-plus-menu" ref={ref}>
      <div style={{ fontSize: 10.5, fontWeight: 700, color: '#71717a', padding: '3px 8px' }}>
        BAĞLAM & AKSİYONLAR (@ / /)
      </div>
      {activeFilePath && (
        <div className="tree-row" {...pressable(() => onAttachFile(activeFilePath))}>
          <Paperclip size={12} color="#60a5fa" />
          <span className="tree-name">Aktif Dosya: {activeFilePath.split('/').pop()}</span>
        </div>
      )}
      <div className="tree-row" {...pressable(onMentionGit)}>
        <AtSign size={12} color="#4ade80" />
        <span className="tree-name">@Git Değişikliklerini Ekle</span>
      </div>
      {skills.map((sk) => (
        <div key={sk.id} className="tree-row" {...pressable(() => onUseSkill(sk))}>
          <Sparkles size={12} color="#a78bfa" />
          <span className="tree-name">
            /{sk.slashCommand} · {sk.name}
          </span>
        </div>
      ))}
    </div>
  );
};
