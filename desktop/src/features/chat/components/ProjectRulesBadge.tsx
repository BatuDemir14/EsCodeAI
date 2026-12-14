import React, { useEffect, useState } from 'react';
import { ScrollText } from 'lucide-react';
import { apiClient } from '../../../services/apiClient';
import type { ProjectRuleFile, ProjectRulesInfo } from '../../../types/api';
import { useWorkspaceStore } from '../../explorer/store';
import { useChatStore } from '../store';

function describeFile(file: ProjectRuleFile, showRoot: boolean): string {
  const name = showRoot ? `${file.rootLabel}/${file.relativePath}` : file.relativePath;
  if (file.omitted) return `${name} — sınır dolduğu için eklenmedi`;
  return `${name} — ~${file.tokens} token${file.truncated ? ' (kırpıldı)' : ''}`;
}

/** Chat header badge listing the project rule files that are added to the system prompt. */
export const ProjectRulesBadge: React.FC = () => {
  const workspacePath = useWorkspaceStore((s) => s.workspacePath);
  // Several roots: the rule files of every root are loaded, so the badge asks for the whole workspace.
  const multiRootWorkspaceId = useWorkspaceStore((s) => (s.roots.length > 1 ? s.workspaceId : ''));
  const rootCount = useWorkspaceStore((s) => s.roots.length);
  const isStreaming = useChatStore((s) => s.isStreaming);
  const [rules, setRules] = useState<ProjectRulesInfo | null>(null);

  // Loaded when the workspace changes and again after every turn (the agent may have edited a rule file).
  useEffect(() => {
    if (!workspacePath) {
      setRules(null);
      return;
    }
    if (isStreaming) return;
    let cancelled = false;
    (multiRootWorkspaceId
      ? apiClient.getProjectRulesForWorkspace(multiRootWorkspaceId)
      : apiClient.getProjectRules(workspacePath)
    )
      .then((r) => !cancelled && setRules(r))
      .catch(() => !cancelled && setRules(null));
    return () => {
      cancelled = true;
    };
  }, [workspacePath, multiRootWorkspaceId, rootCount, isStreaming]);

  if (!rules || rules.files.length === 0) return null;
  const loaded = rules.files.filter((f) => !f.omitted);
  const showRoot = new Set(rules.files.map((f) => f.rootLabel)).size > 1;
  const title = [
    'Sistem mesajına eklenen proje kural dosyaları:',
    ...rules.files.map((f) => describeFile(f, showRoot)),
    rules.truncated ? `Toplam ${rules.maxTotalTokens} token sınırı aşıldı; kurallar kırpıldı.` : ''
  ]
    .filter(Boolean)
    .join('\n');

  return (
    <span
      className="chip"
      style={{ fontSize: 10.5, flexShrink: 0, color: rules.truncated ? '#ffd60a' : undefined }}
      title={title}
      aria-label={title}
      data-testid="project-rules"
    >
      <ScrollText size={10} /> Kurallar {loaded.length}
      {rules.truncated ? ' (kırpıldı)' : ''}
    </span>
  );
};
