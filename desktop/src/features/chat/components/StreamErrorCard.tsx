import React from 'react';
import { AlertTriangle, RotateCcw } from 'lucide-react';
import type { AgentErrorInfo } from '../../../types/api';
import { RefreshModelsButton } from './RefreshModelsButton';

interface StreamErrorCardProps {
  error: AgentErrorInfo;
  onRetry: () => void;
}

/**
 * In-chat card for a failed turn: a short message, the raw provider detail collapsed under "Ayrıntı",
 * and a button that sends the same user message again.
 */
export const StreamErrorCard: React.FC<StreamErrorCardProps> = ({ error, onRetry }) => (
  <div className="stream-error-card" role="alert" data-kind={error.kind}>
    <div className="stream-error-head">
      <AlertTriangle size={14} aria-hidden="true" />
      <span>{error.userMessage}</span>
    </div>
    {error.detail && (
      <details className="stream-error-detail">
        <summary>Ayrıntı</summary>
        <pre>{error.detail}</pre>
      </details>
    )}
    <div style={{ display: 'flex', gap: 6, flexWrap: 'wrap', alignItems: 'center' }}>
      {error.kind === 'ModelUnavailable' && error.providerId && <RefreshModelsButton providerId={error.providerId} />}
      <button type="button" className="stream-error-retry" onClick={onRetry}>
        <RotateCcw size={12} aria-hidden="true" /> Tekrar dene
      </button>
    </div>
  </div>
);
