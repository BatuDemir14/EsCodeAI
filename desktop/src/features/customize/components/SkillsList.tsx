import React, { useState } from 'react';
import { FileText, Pencil, Play, Sparkles, Trash2 } from 'lucide-react';
import type { AgentSkill } from '../../../types/api';
import { useAgentsStore } from '../../agents/store';
import { useChatStore } from '../../chat/store';
import { composeSkillFile, normalizeName, skillFilePath, skillLabel } from '../customizeFiles';
import { useWorkspaceFiles } from '../useWorkspaceFiles';
import { CustomizeRow } from './CustomizeRow';
import { CustomizeSection } from './CustomizeSection';
import { SkillForm, type SkillDraft } from './SkillForm';

type Editing = { kind: 'new' } | { kind: 'edit'; skill: AgentSkill } | null;

const folderOf = (path: string) => path.slice(0, Math.max(0, path.lastIndexOf('/')));

/** Skills: SKILL.md files of the project and the ones stored for every project; `/ad` in chat activates one. */
export const SkillsList: React.FC = () => {
  const skills = useAgentsStore((s) => s.skills);
  const files = useWorkspaceFiles();
  const [editing, setEditing] = useState<Editing>(null);

  const save = async (draft: SkillDraft) => {
    const command = normalizeName(draft.command);
    const existing = editing?.kind === 'edit' ? editing.skill : undefined;
    if (draft.scope === 'project') {
      const path = existing?.filePath ?? skillFilePath(command);
      if (!existing && (skills.some((s) => s.slashCommand === command) || (await files.exists(path)))) {
        throw new Error(`/${command} komutuyla bir skill zaten var.`);
      }
      const folder = folderOf(path).split('/').pop();
      await files.write(path, composeSkillFile(command, draft.name, draft.description, draft.instructions, folder));
    } else {
      await useAgentsStore.getState().saveSkill({
        ...(existing ?? { isEnabled: true }),
        slashCommand: command,
        name: draft.name || command,
        description: draft.description,
        instructionsMarkdown: draft.instructions
      });
    }
    setEditing(null);
  };

  const remove = (skill: AgentSkill) => {
    if (skill.source === 'workspace' && skill.filePath) {
      const folder = folderOf(skill.filePath);
      if (window.confirm(`/${skill.slashCommand} skill'i silinsin mi? ${folder} klasörü silinir; bu geri alınamaz.`)) {
        void files.remove(folder);
      }
    } else if (window.confirm(`/${skill.slashCommand} skill'i silinsin mi?`)) {
      void useAgentsStore.getState().deleteSkill(skill.id);
    }
  };

  const sorted = [...skills].sort((a, b) => a.slashCommand.localeCompare(b.slashCommand));
  return (
    <CustomizeSection
      title="Skill'ler"
      count={skills.length}
      addLabel="Yeni skill"
      onAdd={() => setEditing({ kind: 'new' })}
      emptyText="Skill yok. Skill, sohbette /ad yazınca ajanın izlediği adım adım talimatlardır."
    >
      {editing && (
        <SkillForm
          skill={editing.kind === 'edit' ? editing.skill : undefined}
          hasWorkspace={files.hasWorkspace}
          onSave={save}
          onCancel={() => setEditing(null)}
        />
      )}
      <ul className="cz-rows">
        {sorted.map((s) => {
          const isFile = s.source === 'workspace' && Boolean(s.filePath);
          return (
            <CustomizeRow
              key={s.id}
              icon={<Sparkles size={13} />}
              name={skillLabel(s)}
              description={s.description || s.name}
              badge={isFile ? 'proje' : 'kullanıcı'}
              badgeTone={isFile ? 'project' : 'user'}
              enabled={isFile ? undefined : s.isEnabled}
              onToggle={
                isFile ? undefined : (isEnabled) => void useAgentsStore.getState().saveSkill({ ...s, isEnabled })
              }
              onOpen={() => setEditing({ kind: 'edit', skill: s })}
              actions={[
                {
                  label: 'Sohbette kullan',
                  icon: <Play size={12} />,
                  onClick: () => useChatStore.getState().insertIntoPrompt(`/${s.slashCommand}`)
                },
                { label: 'Düzenle', icon: <Pencil size={12} />, onClick: () => setEditing({ kind: 'edit', skill: s }) },
                ...(isFile
                  ? [{ label: 'Dosyayı aç', icon: <FileText size={12} />, onClick: () => files.open(s.filePath!) }]
                  : []),
                { label: 'Sil', icon: <Trash2 size={12} />, danger: true, onClick: () => remove(s) }
              ]}
            />
          );
        })}
      </ul>
    </CustomizeSection>
  );
};
