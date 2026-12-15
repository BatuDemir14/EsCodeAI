import React, { useState } from 'react';
import { useUpdateStatus } from './useUpdateStatus';

/**
 * Bottom-right notice for application updates: "available" (download on request), "downloading" and "ready"
 * (restart on request). Nothing is downloaded or installed without a click here, and the main process asks once
 * more before it restarts.
 */
export const UpdateBanner: React.FC = () => {
  const { available, status, notice, isStreaming, download, install, dismissNotice } = useUpdateStatus();
  const [hiddenFor, setHiddenFor] = useState<string | null>(null);

  if (!available || !status) return null;
  const visible = status.state === 'available' || status.state === 'downloading' || status.state === 'ready';
  if (!visible || hiddenFor === `${status.state}:${status.version}`) return null;

  return (
    <div className="update-banner" role="status" aria-live="polite">
      {status.state === 'available' && (
        <>
          <span>Yeni sürüm mevcut: {status.version}</span>
          <button type="button" className="btn btn-primary" onClick={() => void download()}>
            İndir
          </button>
          <button type="button" className="btn" onClick={() => setHiddenFor(`available:${status.version}`)}>
            Sonra
          </button>
        </>
      )}
      {status.state === 'downloading' && <span>Güncelleme indiriliyor… %{status.percent ?? 0}</span>}
      {status.state === 'ready' && (
        <>
          <span>Güncelleme hazır: {status.version}</span>
          <button
            type="button"
            className="btn btn-primary"
            disabled={isStreaming}
            title={isStreaming ? 'Ajan yanıt üretirken yeniden başlatılamaz' : undefined}
            onClick={() => void install()}
          >
            Yeniden başlat ve güncelle
          </button>
          <button type="button" className="btn" onClick={() => setHiddenFor(`ready:${status.version}`)}>
            Sonra
          </button>
        </>
      )}
      {notice && (
        <span className="update-banner-notice">
          {notice}{' '}
          <button type="button" className="btn" onClick={dismissNotice} aria-label="Bildirimi kapat">
            ×
          </button>
        </span>
      )}
    </div>
  );
};
