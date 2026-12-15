import React, { useState } from 'react';
import { Plus } from 'lucide-react';
import { useChatStore } from '../../chat/store';
import { useWorkspaceStore } from '../../explorer/store';
import { useSettingsStore } from '../../settings/store';
import { StartBackgroundJobDialog } from './StartBackgroundJobDialog';

/**
 * Starts a background agent job from the Multi-Agent Manager (not only from the chat composer). It uses the chat's
 * current model, mode and permission mode, like "Arka planda çalıştır" in the composer.
 */
export const NewBackgroundJobButton: React.FC = () => {
  const [open, setOpen] = useState(false);
  const workspaceId = useWorkspaceStore((s) => s.workspaceId);
  const roots = useWorkspaceStore((s) => s.roots);
  const modeId = useChatStore((s) => s.selectedModeId);
  const permissionMode = useChatStore((s) => s.permissionMode);
  const providerId = useSettingsStore((s) => s.selectedProviderId);
  const modelId = useSettingsStore((s) => s.selectedModelId);

  return (
    <>
      <button
        className="btn btn-primary"
        style={{ alignSelf: 'flex-start' }}
        disabled={!workspaceId}
        title={workspaceId ? 'Ayrı bir çalışma kopyasında arka plan ajanı başlat' : 'Önce bir klasör açın'}
        onClick={() => setOpen(true)}
      >
        <Plus size={13} /> Yeni arka plan işi
      </button>
      {open && workspaceId && (
        <StartBackgroundJobDialog
          initialPrompt=""
          workspaceId={workspaceId}
          roots={roots}
          modeId={modeId}
          permissionMode={permissionMode}
          providerId={providerId}
          modelId={modelId}
          onClose={() => setOpen(false)}
        />
      )}
    </>
  );
};
