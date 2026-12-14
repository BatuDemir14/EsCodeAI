import React from 'react';
import { OctagonPause, Play } from 'lucide-react';
import { canContinueAfterStop, describeTurnStop } from '../turnStop';

interface TurnStopNoticeProps {
  stopReason: string;
  modeId: string;
  onContinue: () => void;
}

/**
 * In-chat note for a turn the backend stopped early (loop protection or a spent budget). It never sends
 * anything by itself: continuing is always the user's click.
 */
export const TurnStopNotice: React.FC<TurnStopNoticeProps> = ({ stopReason, modeId, onContinue }) => {
  const info = describeTurnStop(stopReason);
  if (!info) return null;

  return (
    <div className="turn-stop-notice" role="status" data-reason={stopReason}>
      <div className="turn-stop-head">
        <OctagonPause size={14} aria-hidden="true" />
        <strong>{info.title}</strong>
      </div>
      <div className="turn-stop-hint">{info.hint}</div>
      {canContinueAfterStop(info, modeId) && (
        <div>
          <button type="button" className="stream-error-retry" onClick={onContinue}>
            <Play size={12} aria-hidden="true" /> Devam et
          </button>
        </div>
      )}
    </div>
  );
};
