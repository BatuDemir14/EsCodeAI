import React from 'react';
import type { SettingsSectionProps } from '../types';

/** Turn traces (issue #59): how long they are kept, how much space they may take, and the opt-in full request text. */
export const TraceSettings: React.FC<SettingsSectionProps> = ({ draft, updateSetting }) => (
  <>
    <div className="setting-row">
      <div>
        <strong>Tur İzlerini Saklama Süresi (gün)</strong>
        <div style={{ fontSize: 12, color: 'var(--text-secondary)' }}>
          Her turun model ve araç çağrıları, süreleri ve bağlam dağılımı bu bilgisayarda saklanır; hiçbir yere
          gönderilmez. Bu süreden eski izler silinir.
        </div>
      </div>
      <input
        className="input-field"
        type="number"
        aria-label="Tur izlerini saklama süresi (gün)"
        min={1}
        max={365}
        style={{ width: 80 }}
        value={draft.traceRetentionDays ?? 30}
        onChange={(e) => updateSetting('traceRetentionDays', Math.min(365, Math.max(1, Number(e.target.value) || 30)))}
      />
    </div>

    <div className="setting-row">
      <div>
        <strong>Tur İzleri İçin En Fazla Alan (MB)</strong>
        <div style={{ fontSize: 12, color: 'var(--text-secondary)' }}>Sınır aşılınca en eski izler önce silinir.</div>
      </div>
      <input
        className="input-field"
        type="number"
        aria-label="Tur izleri için en fazla alan (MB)"
        min={5}
        max={1000}
        style={{ width: 80 }}
        value={draft.traceMaxStorageMb ?? 50}
        onChange={(e) => updateSetting('traceMaxStorageMb', Math.min(1000, Math.max(5, Number(e.target.value) || 50)))}
      />
    </div>

    <div className="setting-row">
      <div>
        <strong>Hata Ayıklama: İsteklerin Tam Metnini Sakla</strong>
        <div style={{ fontSize: 12, color: 'var(--text-secondary)' }}>
          Varsayılan olarak kapalı. Açıkken modele giden her isteğin tamamı (sistem istemi, geçmiş, dosya içerikleri,
          araç sonuçları) izle birlikte bu bilgisayarda saklanır ve disk kullanımını artırır. Kapalıyken yalnızca token
          sayıları ve özetler tutulur. Tam metin oturum dışa aktarımına hiçbir zaman eklenmez.
        </div>
      </div>
      <input
        type="checkbox"
        aria-label="Hata ayıklama için isteklerin tam metnini sakla"
        checked={draft.traceStoreFullRequests ?? false}
        onChange={(e) => updateSetting('traceStoreFullRequests', e.target.checked)}
      />
    </div>
  </>
);
