import React, { useEffect, useState } from 'react';
import { FileText, SquareSlash, Trash2 } from 'lucide-react';
import type { SlashCommandDto } from '../../../types/slashCommands';
import { useAgentsStore } from '../../agents/store';
import { useSlashCommandsStore } from '../../chat/slashCommands/store';
import { commandFilePath, composeCommandFile, normalizeName } from '../customizeFiles';
import { useWorkspaceFiles } from '../useWorkspaceFiles';
import { CommandForm, type CommandDraft } from './CommandForm';
import { CustomizeRow } from './CustomizeRow';
import { CustomizeSection } from './CustomizeSection';

const fileName = (c: SlashCommandDto) => c.name.replace(/^workspace:/, '');

/** Custom slash commands (saved prompts) of the project and of the user; built-in commands are not listed. */
export const CommandsList: React.FC = () => {
  const all = useSlashCommandsStore((s) => s.promptCommands);
  const revision = useAgentsStore((s) => s.customizationRevision);
  const files = useWorkspaceFiles();
  const { roots, workspaceId, workspacePath } = files;
  const [adding, setAdding] = useState(false);
  const commands = all.filter((c) => c.source !== 'builtin');

  useEffect(() => {
    void useSlashCommandsStore
      .getState()
      .load(roots.length > 1 ? { workspaceId } : { workspacePath: workspacePath || null });
  }, [roots.length, workspaceId, workspacePath, revision]);

  const save = async (draft: CommandDraft) => {
    const name = normalizeName(draft.name);
    const path = commandFilePath(name);
    if (all.some((c) => c.name === name) || (await files.exists(path))) {
      throw new Error(`/${name} adında bir komut zaten var.`);
    }
    await files.write(path, composeCommandFile(draft.description, draft.prompt, draft.mode));
    setAdding(false);
  };

  const remove = (c: SlashCommandDto) => {
    const path = commandFilePath(fileName(c));
    if (window.confirm(`/${c.name} komutu silinsin mi? ${path} silinir; bu geri alınamaz.`)) void files.remove(path);
  };

  return (
    <CustomizeSection
      title="Slash komutları"
      count={commands.length}
      addLabel="Yeni slash komutu"
      onAdd={files.hasWorkspace ? () => setAdding(true) : undefined}
      emptyText="Özel komut yok. Komut, /ad yazınca gönderilen kayıtlı bir istemdir."
    >
      {adding && <CommandForm onSave={save} onCancel={() => setAdding(false)} />}
      <ul className="cz-rows">
        {commands.map((c) => {
          const isProject = c.source === 'workspace';
          const path = commandFilePath(fileName(c));
          return (
            <CustomizeRow
              key={`${c.source}:${c.name}`}
              icon={<SquareSlash size={13} />}
              name={`/${c.name}`}
              description={c.shadowedBy ? `${c.description} (aynı adlı kullanıcı komutu öncelikli)` : c.description}
              badge={isProject ? 'proje' : 'kullanıcı'}
              badgeTone={isProject ? (c.shadowedBy ? 'warn' : 'project') : 'user'}
              onOpen={isProject ? () => files.open(path) : undefined}
              actions={
                isProject
                  ? [
                      { label: 'Dosyayı aç', icon: <FileText size={12} />, onClick: () => files.open(path) },
                      { label: 'Sil', icon: <Trash2 size={12} />, danger: true, onClick: () => remove(c) }
                    ]
                  : []
              }
            />
          );
        })}
      </ul>
    </CustomizeSection>
  );
};
