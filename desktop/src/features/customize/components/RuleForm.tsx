import React, { useState } from 'react';
import type { CustomRule } from '../../../types/api';
import { nameProblem } from '../customizeFiles';
import { InlineForm } from './InlineForm';

export type RuleScope = 'user' | 'project';

interface RuleFormProps {
  /** The stored rule being edited; a new rule otherwise. */
  rule?: CustomRule;
  hasWorkspace: boolean;
  onSave: (scope: RuleScope, name: string, content: string) => Promise<void>;
  onCancel: () => void;
}

/** New rule (stored for every project, or a .escode/rules file of this project) or edit of a stored rule. */
export const RuleForm: React.FC<RuleFormProps> = ({ rule, hasWorkspace, onSave, onCancel }) => {
  const [scope, setScope] = useState<RuleScope>(rule ? 'user' : hasWorkspace ? 'project' : 'user');
  const [name, setName] = useState(rule?.name ?? '');
  const [content, setContent] = useState(rule?.content ?? '');
  const problem =
    (scope === 'project' ? nameProblem(name, 'rule') : name.trim() ? null : 'Ad gerekli.') ??
    (content.trim() ? null : 'İçerik gerekli.');
  return (
    <InlineForm
      title={rule ? 'Kuralı düzenle' : 'Yeni kural'}
      problem={problem}
      onSubmit={() => onSave(scope, name.trim(), content.trim())}
      onCancel={onCancel}
    >
      {!rule && (
        <select
          className="input-field"
          aria-label="Kural kapsamı"
          value={scope}
          onChange={(e) => setScope(e.target.value as RuleScope)}
        >
          <option value="project" disabled={!hasWorkspace}>
            Proje (.escode/rules)
          </option>
          <option value="user">Kullanıcı (tüm projeler)</option>
        </select>
      )}
      <input
        className="input-field"
        aria-label="Kural adı"
        placeholder={scope === 'project' ? 'dosya-adi (ör. naming)' : 'Kural başlığı'}
        value={name}
        onChange={(e) => setName(e.target.value)}
      />
      <textarea
        className="input-field"
        aria-label="Kural içeriği"
        rows={4}
        placeholder="Ör. Arayüzleri enjekte et, her public metoda XML açıklaması yaz…"
        value={content}
        onChange={(e) => setContent(e.target.value)}
      />
    </InlineForm>
  );
};
