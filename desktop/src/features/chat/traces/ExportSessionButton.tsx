import React, { useState } from 'react';
import { Download } from 'lucide-react';
import { tracesApi } from '../../../services/tracesApi';
import type { SessionExportFiles } from '../../../types/traces';

/** Browser fallback (no desktop bridge): the browser's own download asks where to save. */
function downloadInBrowser(files: SessionExportFiles) {
  const blob = new Blob([files.json], { type: 'application/json' });
  const url = URL.createObjectURL(blob);
  const a = document.createElement('a');
  a.href = url;
  a.download = `${files.fileBaseName}.json`;
  a.click();
  URL.revokeObjectURL(url);
}

/**
 * "Oturumu dışa aktar": asks the backend for the redacted export and saves it as JSON or Markdown through the
 * desktop save dialog. Keys, tokens, passwords and .env contents are removed by the backend before it answers.
 */
export const ExportSessionButton: React.FC<{ sessionId: string | null | undefined }> = ({ sessionId }) => {
  const [status, setStatus] = useState<string>('');
  const [busy, setBusy] = useState(false);

  const run = async () => {
    if (!sessionId || busy) return;
    setBusy(true);
    setStatus('Dışa aktarılıyor…');
    try {
      const files = await tracesApi.exportSession(sessionId);
      const bridge = window.escodeDesktop?.exportFiles;
      if (bridge) {
        const saved = await bridge.save(files);
        setStatus(saved ? 'Oturum dışa aktarıldı.' : 'Dışa aktarma iptal edildi.');
      } else {
        downloadInBrowser(files);
        setStatus('Oturum dışa aktarıldı.');
      }
    } catch (e) {
      setStatus(`Dışa aktarılamadı: ${e instanceof Error ? e.message : String(e)}`);
    } finally {
      setBusy(false);
    }
  };

  return (
    <>
      <button
        className="icon-btn"
        title="Oturumu dışa aktar (sırlar ayıklanmış JSON / Markdown)"
        aria-label="Oturumu dışa aktar"
        disabled={!sessionId || busy}
        onClick={() => void run()}
      >
        <Download size={14} />
      </button>
      <span role="status" aria-live="polite" className="visually-hidden">
        {status}
      </span>
    </>
  );
};
