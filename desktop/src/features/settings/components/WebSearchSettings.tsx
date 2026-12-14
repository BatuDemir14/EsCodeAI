import React, { useEffect, useState } from 'react';
import { webSearchApi } from '../../../services/webSearchApi';
import type { WebSearchProviderId, WebSearchSettings as Settings } from '../../../types/webSearch';

const PROVIDER_LABELS: Record<WebSearchProviderId, string> = {
  none: 'Kapalı',
  brave: 'Brave Search (api.search.brave.com)',
  tavily: 'Tavily (api.tavily.com)'
};

/**
 * Settings of the agent's `web_search` tool: provider, API key and on/off. The key is sent once and never shown
 * again (the backend does not return it); search is off until a provider with a key is chosen.
 */
export const WebSearchSettings: React.FC = () => {
  const [settings, setSettings] = useState<Settings | null>(null);
  const [provider, setProvider] = useState<WebSearchProviderId>('none');
  const [apiKey, setApiKey] = useState('');
  const [message, setMessage] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  useEffect(() => {
    let cancelled = false;
    webSearchApi
      .getSettings()
      .then((loaded) => {
        if (cancelled) return;
        setSettings(loaded);
        setProvider(loaded.provider);
      })
      .catch((err: unknown) => {
        if (!cancelled)
          setMessage(`Web arama ayarları yüklenemedi: ${err instanceof Error ? err.message : String(err)}`);
      });
    return () => {
      cancelled = true;
    };
  }, []);

  const save = async (key: string | null) => {
    setBusy(true);
    setMessage(null);
    try {
      const saved = await webSearchApi.saveSettings({ provider, apiKey: key });
      setSettings(saved);
      setApiKey('');
      setMessage(saved.enabled ? 'Kaydedildi. Web araması açık.' : 'Kaydedildi. Web araması kapalı.');
    } catch (err) {
      setMessage(`Kaydedilemedi: ${err instanceof Error ? err.message : String(err)}`);
    } finally {
      setBusy(false);
    }
  };

  const hasKey = provider !== 'none' && (settings?.providersWithKey.includes(provider) ?? false);
  const providers = settings?.availableProviders ?? ['brave', 'tavily'];

  return (
    <div className="setting-card" style={{ marginTop: 16 }}>
      <div className="setting-row" style={{ alignItems: 'flex-start' }}>
        <div>
          <strong>Web Araması (web_search)</strong>
          <div style={{ fontSize: 12, color: 'var(--text-secondary)' }}>
            Açıkken ajan güncel kütüphane sürümleri ve API&apos;ler için web&apos;de arama yapabilir. Arama sorgusu
            seçilen sağlayıcıya her aramada onay sorulmadan gönderilir ve kod parçaları veya proje adları içerebilir;
            sorgu iş akışında görünür. Sonuç sayfaları otomatik açılmaz; ajan bir sayfayı okumak için{' '}
            <code>web_fetch</code> kullanır ve bunun için ana makine onayı ister (yerel ve özel ağ adresleri
            engellidir). Web içeriği güvenilmeyen veri olarak işaretlenir. Anahtar şifreli saklanır ve bir daha
            gösterilmez.
          </div>
          <div style={{ fontSize: 12, marginTop: 6 }} aria-live="polite">
            Durum: <strong>{settings?.enabled ? `Açık · ${PROVIDER_LABELS[settings.provider]}` : 'Kapalı'}</strong>
          </div>
        </div>
      </div>

      <div className="setting-row">
        <strong>Sağlayıcı</strong>
        <select
          className="select-field"
          aria-label="Web arama sağlayıcısı"
          value={provider}
          disabled={!settings || busy}
          onChange={(e) => setProvider(e.target.value as WebSearchProviderId)}
        >
          <option value="none">{PROVIDER_LABELS.none}</option>
          {providers.map((p) => (
            <option key={p} value={p}>
              {PROVIDER_LABELS[p]}
            </option>
          ))}
        </select>
      </div>

      {provider !== 'none' && (
        <div className="setting-row">
          <strong>API Anahtarı</strong>
          <div style={{ display: 'flex', gap: 6 }}>
            <input
              className="input-field"
              type="password"
              autoComplete="off"
              aria-label="Web arama API anahtarı"
              placeholder={hasKey ? 'Kayıtlı anahtar var · değiştirmek için yenisini girin' : 'API anahtarı'}
              value={apiKey}
              onChange={(e) => setApiKey(e.target.value)}
            />
            {hasKey && (
              <button className="btn" disabled={busy} onClick={() => void save('')}>
                Anahtarı Sil
              </button>
            )}
          </div>
        </div>
      )}

      <div style={{ display: 'flex', justifyContent: 'flex-end', gap: 8, alignItems: 'center' }}>
        {message && <span style={{ fontSize: 12, color: 'var(--text-secondary)' }}>{message}</span>}
        <button
          className="btn btn-primary"
          disabled={!settings || busy}
          onClick={() => void save(apiKey.trim() ? apiKey.trim() : null)}
        >
          Kaydet
        </button>
      </div>
    </div>
  );
};
