import type { UpdateStatus } from '../../types/desktopUpdates';

export const RELEASES_URL = 'https://github.com/emresoyleriz/EsCodeAI/releases';

const DISABLED_REASONS: Record<string, string> = {
  development: 'Geliştirme sürümünde güncelleme denetlenmez.',
  test: 'Bu ortamda güncelleme denetimi kapalı.',
  'disabled-in-settings': 'Otomatik güncelleme ayarlardan kapatıldı.',
  'unsigned-mac': `Bu sürüm Apple Developer ID ile imzalı değil; otomatik güncelleme kapalı. Yeni sürümleri ${RELEASES_URL} adresinden indirin.`,
  'unsigned-win': `Bu sürüm imzalı değil (veya yayıncı adı tanımlı değil); otomatik güncelleme kapalı. Yeni sürümleri ${RELEASES_URL} adresinden indirin.`,
  'linux-manual': `Linux'ta güncellemeler imza ile doğrulanamadığı için elle kurulur: ${RELEASES_URL}`
};

const REFUSALS: Record<string, string> = {
  'agent-turn-running': 'Ajan yanıt üretirken yeniden başlatılamaz. Tur bitince tekrar deneyin.',
  'background-jobs-running': 'Arka planda çalışan ajan görevleri var. Bitince ya da durdurulunca tekrar deneyin.',
  declined: 'Güncelleme ertelendi.',
  'not-ready': 'Güncelleme henüz indirilmedi.',
  'not-available': 'İndirilecek bir güncelleme yok.',
  'download-failed': 'Güncelleme indirilemedi.'
};

/** One-line Turkish description of an update status for the settings page. */
export function describeUpdateStatus(status: UpdateStatus): string {
  switch (status.state) {
    case 'disabled':
      return DISABLED_REASONS[status.reason ?? ''] ?? 'Otomatik güncelleme kapalı.';
    case 'checking':
      return 'Güncellemeler denetleniyor…';
    case 'available':
      return `Yeni sürüm mevcut: ${status.version ?? ''}`.trim();
    case 'downloading':
      return `Güncelleme indiriliyor… %${status.percent ?? 0}`;
    case 'ready':
      return `Güncelleme indirildi (${status.version ?? 'yeni sürüm'}); yeniden başlatınca kurulur.`;
    case 'up-to-date':
      return 'EsCode güncel.';
    case 'error':
      return `Güncelleme denetlenemedi: ${status.message ?? 'bilinmeyen hata'}`;
    default:
      return 'Güncelleme durumu bekleniyor.';
  }
}

export function describeRefusal(reason: string | undefined): string {
  if (!reason) return 'İşlem yapılamadı.';
  return REFUSALS[reason] ?? DISABLED_REASONS[reason] ?? 'İşlem yapılamadı.';
}
