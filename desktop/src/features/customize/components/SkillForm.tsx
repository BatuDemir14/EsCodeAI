import React, { useState } from 'react';
import type { AgentSkill } from '../../../types/api';
import { nameProblem } from '../customizeFiles';
import { InlineForm } from './InlineForm';

export type SkillScope = 'user' | 'project';

export interface SkillDraft {
  scope: SkillScope;
  /** What the user types after '/'; also the folder of a project skill. */
  command: string;
  /** Display name; empty means the command. */
  name: string;
  description: string;
  instructions: string;
}

interface SkillFormProps {
  skill?: AgentSkill;
  hasWorkspace: boolean;
  onSave: (draft: SkillDraft) => Promise<void>;
  onCancel: () => void;
}

/** New skill (a .escode/skills/<ad>/SKILL.md of this project, or stored for every project) or edit of one. */
export const SkillForm: React.FC<SkillFormProps> = ({ skill, hasWorkspace, onSave, onCancel }) => {
  const editingFile = skill?.source === 'workspace';
  const [scope, setScope] = useState<SkillScope>(
    skill ? (editingFile ? 'project' : 'user') : hasWorkspace ? 'project' : 'user'
  );
  const [command, setCommand] = useState(skill?.slashCommand ?? '');
  const [name, setName] = useState(skill && skill.name !== skill.slashCommand ? skill.name : '');
  const [description, setDescription] = useState(skill?.description ?? '');
  const [instructions, setInstructions] = useState(skill?.instructionsMarkdown ?? '');
  const problem =
    nameProblem(command, 'skill') ??
    (description.trim() ? null : 'Kısa bir açıklama yazın (ne yapar, ne zaman kullanılır).') ??
    (instructions.trim() ? null : 'Talimatlar gerekli.');

  return (
    <InlineForm
      title={skill ? `/${skill.slashCommand} skill'ini düzenle` : 'Yeni skill'}
      problem={problem}
      onSubmit={() =>
        onSave({
          scope,
          command,
          name: name.trim(),
          description: description.trim(),
          instructions: instructions.trim()
        })
      }
      onCancel={onCancel}
    >
      {!skill && (
        <select
          className="input-field"
          aria-label="Skill kapsamı"
          value={scope}
          onChange={(e) => setScope(e.target.value as SkillScope)}
        >
          <option value="project" disabled={!hasWorkspace}>
            Proje (.escode/skills/&lt;ad&gt;/SKILL.md)
          </option>
          <option value="user">Kullanıcı (tüm projeler)</option>
        </select>
      )}
      <input
        className="input-field"
        aria-label="Slash komutu"
        placeholder="/ sonrası yazılan komut (ör. rn-test)"
        value={command}
        disabled={Boolean(skill)}
        onChange={(e) => setCommand(e.target.value)}
      />
      <input
        className="input-field"
        aria-label="Görünen ad"
        placeholder="Görünen ad (isteğe bağlı, ör. React Native Test)"
        value={name}
        onChange={(e) => setName(e.target.value)}
      />
      <input
        className="input-field"
        aria-label="Skill açıklaması"
        placeholder="Ne yapar, ne zaman kullanılır?"
        value={description}
        onChange={(e) => setDescription(e.target.value)}
      />
      <textarea
        className="input-field"
        aria-label="Skill talimatları"
        rows={5}
        placeholder={'# Başlık\n1. Adım…\n2. Adım…'}
        value={instructions}
        onChange={(e) => setInstructions(e.target.value)}
      />
    </InlineForm>
  );
};
