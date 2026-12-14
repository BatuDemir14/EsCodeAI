import React, { useState } from 'react';
import { RefreshCw } from 'lucide-react';
import { useSettingsStore } from '../../settings/store';

/** "Listeyi yenile" on a ModelUnavailable error: fetches the provider's current model list (Model Studio refresh). */
export const RefreshModelsButton: React.FC<{ providerId: string }> = ({ providerId }) => {
  const [state, setState] = useState<{ busy: boolean; text: string }>({ busy: false, text: '' });

  const refresh = async () => {
    setState({ busy: true, text: '' });
    try {
      const updated = await useSettingsStore.getState().discoverModels(providerId);
      const usable = updated.models.filter((m) => !m.isUnavailable).length;
      setState({
        busy: false,
        text: `Liste yenilendi: ${usable} model. Model seçiciden başka bir model seçip tekrar deneyin.`
      });
    } catch (err: unknown) {
      setState({ busy: false, text: `Liste yenilenemedi: ${err instanceof Error ? err.message : String(err)}` });
    }
  };

  return (
    <>
      <button type="button" className="stream-error-retry" disabled={state.busy} onClick={() => void refresh()}>
        <RefreshCw size={12} aria-hidden="true" /> Listeyi yenile
      </button>
      {state.text && (
        <span role="status" style={{ fontSize: 11.5 }}>
          {state.text}
        </span>
      )}
    </>
  );
};
