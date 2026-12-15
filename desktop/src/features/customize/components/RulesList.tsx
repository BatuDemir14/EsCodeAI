import React, { useEffect, useState } from 'react';
import { FileText, Pencil, ScrollText, Trash2 } from 'lucide-react';
import { apiClient } from '../../../services/apiClient';
import type { CustomRule, ProjectRuleFile } from '../../../types/api';
import { useAgentsStore } from '../../agents/store';
import { RULES_DIR, ruleFilePath } from '../customizeFiles';
import { useWorkspaceFiles } from '../useWorkspaceFiles';
import { CustomizeRow } from './CustomizeRow';
import { CustomizeSection } from './CustomizeSection';
import { RuleForm, type RuleScope } from './RuleForm';

type Editing = { kind: 'new' } | { kind: 'edit'; rule: CustomRule } | null;

/** Stored rules (every project) and the project's rule files (AGENTS.md, CLAUDE.md, .escode/rules/*.md …). */
export const RulesList: React.FC = () => {
  const rules = useAgentsStore((s) => s.rules);
  const revision = useAgentsStore((s) => s.customizationRevision);
  const files = useWorkspaceFiles();
  const { roots, workspaceId, workspacePath } = files;
  const [projectFiles, setProjectFiles] = useState<ProjectRuleFile[]>([]);
  const [editing, setEditing] = useState<Editing>(null);

  useEffect(() => {
    let cancelled = false;
    const load =
      roots.length > 1 && workspaceId
        ? apiClient.getProjectRulesForWorkspace(workspaceId)
        : workspacePath
          ? apiClient.getProjectRules(workspacePath)
          : Promise.resolve({ files: [], truncated: false, maxTotalTokens: 0 });
    load.then((info) => !cancelled && setProjectFiles(info.files)).catch(() => !cancelled && setProjectFiles([]));
    return () => {
      cancelled = true;
    };
  }, [roots.length, workspaceId, workspacePath, revision]);

  const save = async (scope: RuleScope, name: string, content: string) => {
    if (editing?.kind === 'edit') {
      await useAgentsStore.getState().saveRule({ ...editing.rule, name, content });
    } else if (scope === 'project') {
      await files.write(ruleFilePath(name), `${content}\n`);
    } else {
      await useAgentsStore.getState().saveRule({ name, scope: 'global', content, isEnabled: true });
    }
    setEditing(null);
  };

  const deleteRule = (rule: CustomRule) => {
    if (window.confirm(`'${rule.name}' kuralı silinsin mi?`)) void useAgentsStore.getState().deleteRule(rule.id);
  };
  const deleteFile = (file: ProjectRuleFile) => {
    if (window.confirm(`${file.relativePath} dosyası silinsin mi? Bu geri alınamaz.`))
      void files.remove(file.relativePath);
  };
  const ownFiles = roots.length > 1 ? projectFiles.filter((f) => f.rootLabel === roots[0].name) : projectFiles;
  const otherFiles = projectFiles.filter((f) => !ownFiles.includes(f));

  return (
    <CustomizeSection
      title="Kurallar"
      count={rules.length + projectFiles.length}
      addLabel="Yeni kural"
      onAdd={() => setEditing({ kind: 'new' })}
      emptyText="Kural yok. Kurallar her mesajda ajana eklenen kalıcı kurallardır."
    >
      {editing && (
        <RuleForm
          rule={editing.kind === 'edit' ? editing.rule : undefined}
          hasWorkspace={files.hasWorkspace}
          onSave={save}
          onCancel={() => setEditing(null)}
        />
      )}
      <ul className="cz-rows">
        {ownFiles.map((f) => (
          <CustomizeRow
            key={`${f.rootLabel}:${f.relativePath}`}
            icon={<FileText size={13} />}
            name={f.relativePath.split('/').pop() ?? f.relativePath}
            description={
              f.omitted
                ? 'Kural bütçesi doldu; bu dosya eklenmiyor.'
                : f.relativePath.includes('/')
                  ? f.relativePath
                  : undefined
            }
            badge="proje"
            badgeTone={f.omitted ? 'warn' : 'project'}
            onOpen={() => files.open(f.relativePath)}
            actions={[
              { label: 'Düzenle', icon: <Pencil size={12} />, onClick: () => files.open(f.relativePath) },
              ...(f.relativePath.startsWith(`${RULES_DIR}/`)
                ? [{ label: 'Sil', icon: <Trash2 size={12} />, danger: true, onClick: () => deleteFile(f) }]
                : [])
            ]}
          />
        ))}
        {otherFiles.map((f) => (
          <CustomizeRow
            key={`${f.rootLabel}:${f.relativePath}`}
            icon={<FileText size={13} />}
            name={`${f.rootLabel}: ${f.relativePath}`}
            badge="proje"
            badgeTone="project"
          />
        ))}
        {rules.map((r) => (
          <CustomizeRow
            key={r.id}
            icon={<ScrollText size={13} />}
            name={r.name}
            description={r.content}
            badge="kullanıcı"
            enabled={r.isEnabled}
            onToggle={(isEnabled) => void useAgentsStore.getState().saveRule({ ...r, isEnabled })}
            onOpen={() => setEditing({ kind: 'edit', rule: r })}
            actions={[
              { label: 'Düzenle', icon: <Pencil size={12} />, onClick: () => setEditing({ kind: 'edit', rule: r }) },
              { label: 'Sil', icon: <Trash2 size={12} />, danger: true, onClick: () => deleteRule(r) }
            ]}
          />
        ))}
      </ul>
    </CustomizeSection>
  );
};
