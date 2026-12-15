import React, { useState } from 'react';
import type { HookEntrySave } from '../../../types/customize';
import type { HookDto, HookEvent, HookSource } from '../../../types/hooks';
import { HOOK_EVENT_LABELS } from '../../hooks/hookLabels';
import { InlineForm } from './InlineForm';

const EVENTS = Object.keys(HOOK_EVENT_LABELS) as HookEvent[];
const isToolEvent = (e: HookEvent) => e === 'PreToolUse' || e === 'PostToolUse';

interface HookFormProps {
  /** The hook being edited with its file's source; a new hook otherwise. */
  hook?: HookDto;
  source?: HookSource;
  hasWorkspace: boolean;
  onSave: (entry: Omit<HookEntrySave, 'workspaceRoot'>) => Promise<void>;
  onCancel: () => void;
}

/**
 * New or edited hook. Project hooks (.escode/hooks.json) run one program directly and only after the user approves
 * the changed file; the shell option exists for the user's own hooks.json only.
 */
export const HookForm: React.FC<HookFormProps> = ({ hook, source, hasWorkspace, onSave, onCancel }) => {
  const [scope, setScope] = useState<HookSource>(source ?? (hasWorkspace ? 'workspace' : 'user'));
  const [event, setEvent] = useState<HookEvent>(hook?.event ?? 'PostToolUse');
  const [matcher, setMatcher] = useState(hook?.matcher ?? '');
  const [command, setCommand] = useState(hook?.command ?? '');
  const [timeout, setTimeoutValue] = useState(String(hook?.timeoutSeconds ?? 30));
  const [shell, setShell] = useState(hook?.shell ?? false);
  const seconds = Number(timeout);
  const problem = !command.trim()
    ? 'Komut gerekli.'
    : !Number.isInteger(seconds) || seconds < 1 || seconds > 600
      ? 'Zaman aşımı 1 ile 600 saniye arasında olmalı.'
      : null;

  return (
    <InlineForm
      title={hook ? "Hook'u düzenle" : 'Yeni hook'}
      problem={problem}
      onSubmit={() =>
        onSave({
          source: scope,
          replaceKey: hook?.key ?? null,
          event,
          matcher: isToolEvent(event) && matcher.trim() ? matcher.trim() : null,
          command: command.trim(),
          args: hook?.args ?? null,
          shell: scope === 'user' && shell,
          cwd: hook?.cwd ?? null,
          timeoutSeconds: seconds,
          env: hook?.env ?? null
        })
      }
      onCancel={onCancel}
    >
      {!hook && (
        <select
          className="input-field"
          aria-label="Hook kapsamı"
          value={scope}
          onChange={(e) => setScope(e.target.value as HookSource)}
        >
          <option value="workspace" disabled={!hasWorkspace}>
            Proje (.escode/hooks.json)
          </option>
          <option value="user">Kullanıcı (hooks.json, tüm projeler)</option>
        </select>
      )}
      <select
        className="input-field"
        aria-label="Hook olayı"
        value={event}
        onChange={(e) => setEvent(e.target.value as HookEvent)}
      >
        {EVENTS.map((e) => (
          <option key={e} value={e}>
            {HOOK_EVENT_LABELS[e]} ({e})
          </option>
        ))}
      </select>
      {isToolEvent(event) && (
        <input
          className="input-field"
          aria-label="Araç eşleştirici"
          placeholder="Araçlar (ör. write_file|edit_file); boş = tümü"
          value={matcher}
          onChange={(e) => setMatcher(e.target.value)}
        />
      )}
      <input
        className="input-field cz-mono"
        aria-label="Hook komutu"
        placeholder={hook?.args?.length ? 'Program' : 'Ör. npx prettier --write $ESCODE_FILE_PATH'}
        value={command}
        onChange={(e) => setCommand(e.target.value)}
      />
      {hook?.args?.length ? <div className="cz-hint">Argümanlar: {hook.args.join(' ')}</div> : null}
      <label className="cz-inline-field">
        Zaman aşımı (sn)
        <input
          className="input-field"
          type="number"
          min={1}
          max={600}
          aria-label="Zaman aşımı (saniye)"
          value={timeout}
          onChange={(e) => setTimeoutValue(e.target.value)}
        />
      </label>
      {scope === 'user' && (
        <label className="cz-inline-field">
          <input type="checkbox" checked={shell} onChange={(e) => setShell(e.target.checked)} />
          Kabukta çalıştır (shell)
        </label>
      )}
      {scope === 'workspace' && (
        <div className="cz-hint">
          Proje hook'ları kabuk kullanamaz ve dosya değiştiği için siz onaylayana kadar çalışmaz. Çıkış kodu 2 aracı
          engeller.
        </div>
      )}
    </InlineForm>
  );
};
