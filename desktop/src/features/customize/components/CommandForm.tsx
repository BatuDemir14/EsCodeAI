import React, { useState } from 'react';
import { useSettingsStore } from '../../settings/store';
import { nameProblem } from '../customizeFiles';
import { InlineForm } from './InlineForm';

export interface CommandDraft {
  name: string;
  description: string;
  prompt: string;
  mode: string;
}

interface CommandFormProps {
  onSave: (draft: CommandDraft) => Promise<void>;
  onCancel: () => void;
}

/** New project slash command: a saved prompt in .escode/commands/<ad>.md; $ARGUMENTS is the text after the name. */
export const CommandForm: React.FC<CommandFormProps> = ({ onSave, onCancel }) => {
  const modes = useSettingsStore((s) => s.modes);
  const [name, setName] = useState('');
  const [description, setDescription] = useState('');
  const [prompt, setPrompt] = useState('');
  const [mode, setMode] = useState('');
  const problem =
    nameProblem(name, 'command') ??
    (description.trim() ? null : 'Kısa bir açıklama yazın.') ??
    (prompt.trim() ? null : 'Komut metni gerekli.');
  return (
    <InlineForm
      title="Yeni slash komutu"
      problem={problem}
      onSubmit={() => onSave({ name, description: description.trim(), prompt: prompt.trim(), mode })}
      onCancel={onCancel}
    >
      <input
        className="input-field"
        aria-label="Komut adı"
        placeholder="komut-adi (ör. fix-tests)"
        value={name}
        onChange={(e) => setName(e.target.value)}
      />
      <input
        className="input-field"
        aria-label="Komut açıklaması"
        placeholder="Menüde görünen kısa açıklama"
        value={description}
        onChange={(e) => setDescription(e.target.value)}
      />
      <textarea
        className="input-field"
        aria-label="Komut metni"
        rows={4}
        placeholder="Ör. $ARGUMENTS içindeki başarısız testleri düzelt."
        value={prompt}
        onChange={(e) => setPrompt(e.target.value)}
      />
      <select className="input-field" aria-label="Komut modu" value={mode} onChange={(e) => setMode(e.target.value)}>
        <option value="">Mod: seçili mod</option>
        {modes.map((m) => (
          <option key={m.id} value={m.id}>
            Mod: {m.name}
          </option>
        ))}
      </select>
    </InlineForm>
  );
};
