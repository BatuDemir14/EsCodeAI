import React, { useCallback, useEffect, useState } from 'react';
import { Pencil, RefreshCw, ShieldAlert, ShieldCheck, Trash2, Webhook } from 'lucide-react';
import { hooksApi } from '../../../services/hooksApi';
import type { HookEntrySave } from '../../../types/customize';
import type { HookDto, HookFileDto, HookList } from '../../../types/hooks';
import { useAgentsStore } from '../../agents/store';
import { HookApprovalDialog } from '../../hooks/components/HookApprovalDialog';
import { hookArgv, toSafeDisplay } from '../../hooks/displaySafe';
import { HOOK_EVENT_LABELS, hookRunSummary } from '../../hooks/hookLabels';
import { useWorkspaceFiles } from '../useWorkspaceFiles';
import { CustomizeRow } from './CustomizeRow';
import { CustomizeSection } from './CustomizeSection';
import { HookForm } from './HookForm';

type Editing = { kind: 'new' } | { kind: 'edit'; hook: HookDto; file: HookFileDto } | null;

/** The command as one line, with hidden characters visibly escaped (it is untrusted project content). */
const commandLine = (hook: HookDto) =>
  hookArgv(hook)
    .map((a) =>
      toSafeDisplay(a, { maxChars: 120 })
        .parts.map((p) => p.text)
        .join('')
    )
    .join(' ');

/** Hooks of the user's hooks.json and the project's .escode/hooks.json: list, add, edit, delete, approve. */
export const HooksList: React.FC = () => {
  const revision = useAgentsStore((s) => s.customizationRevision);
  const files = useWorkspaceFiles();
  const { roots, workspaceId, workspacePath, rootPath } = files;
  const [list, setList] = useState<HookList | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [editing, setEditing] = useState<Editing>(null);
  const [reviewing, setReviewing] = useState<HookFileDto | null>(null);

  const reload = useCallback(async () => {
    try {
      setList(await hooksApi.list(roots.length > 1 ? { workspaceId } : { workspacePath: workspacePath || null }));
      setError(null);
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    }
  }, [roots.length, workspaceId, workspacePath]);

  useEffect(() => {
    void reload();
  }, [reload, revision]);

  const act = async (action: () => Promise<unknown>) => {
    try {
      await action();
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    }
    await reload();
  };

  const save = async (entry: Omit<HookEntrySave, 'workspaceRoot'>) => {
    const file = editing?.kind === 'edit' ? editing.file : undefined;
    const workspaceRoot = entry.source === 'workspace' ? (file?.rootPath ?? rootPath) : null;
    await hooksApi.saveEntry({ ...entry, workspaceRoot });
    setEditing(null);
    await reload();
  };

  const remove = (hook: HookDto, file: HookFileDto) => {
    const label = `${HOOK_EVENT_LABELS[hook.event] ?? hook.event}: ${commandLine(hook)}`;
    if (window.confirm(`Bu hook silinsin mi?\n${label}`)) {
      void act(() => hooksApi.deleteEntry(file.source, file.rootPath ?? null, hook.key));
    }
  };

  const hookFiles = list?.files ?? [];
  const count = hookFiles.reduce((n, f) => n + f.hooks.length, 0);
  return (
    <CustomizeSection
      title="Hook'lar"
      count={count}
      addLabel="Yeni hook"
      onAdd={() => setEditing({ kind: 'new' })}
      emptyText="Hook yok. Hook, ajan bir aracı çalıştırmadan önce/sonra ya da tur bitince çalışan komuttur."
      actions={
        <button
          className="icon-btn"
          title="Hook'ları yenile"
          aria-label="Hook'ları yenile"
          onClick={() => void reload()}
        >
          <RefreshCw size={11} />
        </button>
      }
    >
      {error && (
        <div className="cz-form-error" role="alert">
          {error}
        </div>
      )}
      {editing && (
        <HookForm
          hook={editing.kind === 'edit' ? editing.hook : undefined}
          source={editing.kind === 'edit' ? editing.file.source : undefined}
          hasWorkspace={files.hasWorkspace}
          onSave={save}
          onCancel={() => setEditing(null)}
        />
      )}
      {hookFiles.map((file) => (
        <ul
          key={file.filePath}
          className="cz-rows"
          aria-label={file.source === 'workspace' ? 'Proje hook’ları' : 'Kullanıcı hook’ları'}
        >
          {file.source === 'workspace' && file.hooks.length > 0 && (
            <li className="cz-approval" data-approved={file.approved ? 'true' : 'false'}>
              {file.approved ? <ShieldCheck size={12} /> : <ShieldAlert size={12} />}
              <span>{file.approved ? 'Proje hook’ları onaylı' : 'Proje hook’ları onay bekliyor (çalışmaz)'}</span>
              {file.approved ? (
                <button className="btn cz-mini" onClick={() => void act(() => hooksApi.revoke(file.rootPath ?? ''))}>
                  Onayı geri al
                </button>
              ) : (
                <button className="btn btn-primary cz-mini" onClick={() => setReviewing(file)}>
                  İncele ve onayla
                </button>
              )}
            </li>
          )}
          {file.hooks.map((hook) => (
            <CustomizeRow
              key={hook.key}
              icon={<Webhook size={13} />}
              name={`${HOOK_EVENT_LABELS[hook.event] ?? hook.event}${hook.matcher ? ` · ${hook.matcher}` : ''}`}
              description={commandLine(hook) + (hook.lastRun ? `\nSon çalışma: ${hookRunSummary(hook.lastRun)}` : '')}
              badge={file.source === 'workspace' ? 'proje' : 'kullanıcı'}
              badgeTone={file.source === 'workspace' ? (file.approved ? 'project' : 'warn') : 'user'}
              enabled={hook.enabled}
              onToggle={(enabled) => void act(() => hooksApi.setEnabled(hook.key, enabled))}
              onOpen={() => setEditing({ kind: 'edit', hook, file })}
              actions={[
                {
                  label: 'Düzenle',
                  icon: <Pencil size={12} />,
                  onClick: () => setEditing({ kind: 'edit', hook, file })
                },
                { label: 'Sil', icon: <Trash2 size={12} />, danger: true, onClick: () => remove(hook, file) }
              ]}
            />
          ))}
        </ul>
      ))}
      {list && list.problems.length > 0 && (
        <ul className="cz-problems">
          {list.problems.map((p, i) => (
            <li key={`${p.file}-${i}`} title={p.message}>
              <code>{p.file}</code>: {p.message}
            </li>
          ))}
        </ul>
      )}
      {reviewing && (
        <HookApprovalDialog
          file={reviewing}
          onClose={() => setReviewing(null)}
          onApprove={async () => {
            await hooksApi.approve(reviewing.rootPath ?? '', reviewing.fingerprint);
            setReviewing(null);
            await reload();
          }}
        />
      )}
    </CustomizeSection>
  );
};
