import React, { useState } from 'react';
import { X } from 'lucide-react';
import type { SettingsSectionProps } from '../types';
import { normalizeDomainInput } from '../webDomains';

/**
 * Domains `web_fetch` may read without asking ("always" approvals). Every other domain is asked about in the chat
 * first, showing the full URL; removing a domain here makes the agent ask again.
 */
export const WebFetchDomainSettings: React.FC<SettingsSectionProps> = ({ draft, updateSetting }) => {
  const [input, setInput] = useState('');
  const [error, setError] = useState<string | null>(null);
  const domains = draft.webFetchAllowedDomains ?? [];

  const add = async () => {
    const domain = normalizeDomainInput(input);
    if (!domain) {
      setError('Geçerli bir alan adı girin (ör. docs.python.org).');
      return;
    }
    setError(null);
    setInput('');
    if (!domains.includes(domain)) await updateSetting('webFetchAllowedDomains', [...domains, domain]);
  };

  return (
    <div className="setting-row" style={{ alignItems: 'flex-start', flexDirection: 'column', gap: 8 }}>
      <div>
        <strong>Web Sayfası Okuma İzinleri (web_fetch)</strong>
        <div style={{ fontSize: 12, color: 'var(--text-secondary)' }}>
          Ajan bir web sayfasını okumadan önce, Ask ve Plan modları dahil, alan adı için onayınızı ister ve tam adresi
          (sorgu dizesi dahil) gösterir; adresteki her şey o siteye gönderilir. Burada listelenen alan adları sorulmadan
          okunur; eşleşme kayıtlı alan adına göredir (docs.python.org eklemek python.org&apos;un tamamına izin verir).
          Bir alan adını kaldırdığınızda ajan yeniden sorar. &quot;Bu oturumda&quot; izinleri sohbet silinince veya
          uygulama yeniden başlayınca biter.
        </div>
      </div>

      {domains.length === 0 ? (
        <div style={{ fontSize: 12, color: 'var(--text-secondary)' }}>Her zaman izinli alan adı yok.</div>
      ) : (
        <ul aria-label="Her zaman izinli alan adları" style={{ margin: 0, paddingLeft: 0, listStyle: 'none' }}>
          {domains.map((d) => (
            <li key={d} style={{ display: 'flex', alignItems: 'center', gap: 6, fontSize: 12.5 }}>
              <code>{d}</code>
              <button
                className="icon-btn"
                aria-label={`${d} iznini kaldır`}
                onClick={() =>
                  void updateSetting(
                    'webFetchAllowedDomains',
                    domains.filter((x) => x !== d)
                  )
                }
              >
                <X size={12} />
              </button>
            </li>
          ))}
        </ul>
      )}

      <div style={{ display: 'flex', gap: 6 }}>
        <input
          className="input-field"
          aria-label="İzinli alan adı ekle"
          placeholder="ör. learn.microsoft.com"
          value={input}
          onChange={(e) => setInput(e.target.value)}
          onKeyDown={(e) => {
            if (e.key === 'Enter') void add();
          }}
        />
        <button className="btn" onClick={() => void add()}>
          Ekle
        </button>
      </div>
      {error && <div style={{ fontSize: 12, color: '#f87171' }}>{error}</div>}
    </div>
  );
};
