import type { CodeIndexStatus } from './types';

const number = new Intl.NumberFormat('tr-TR');

/** One-line description of an index for the explorer: what exists, or how far the build is. */
export function describeIndex(status: CodeIndexStatus | undefined): string {
  if (!status) return 'İndeks durumu yükleniyor…';
  switch (status.state) {
    case 'queued':
      return 'İndeksleme sırada…';
    case 'indexing':
      return status.progressTotal > 0
        ? `İndeksleniyor… ${number.format(status.progressProcessed)} / ${number.format(status.progressTotal)} dosya`
        : 'İndeksleniyor…';
    case 'failed':
      return `İndeksleme başarısız: ${status.error ?? 'bilinmeyen hata'}`;
    case 'ready':
      return `${number.format(status.fileCount)} dosya · ${number.format(status.symbolCount)} sembol${updatedSuffix(status.lastUpdatedUtc)}`;
    default:
      return 'Bu proje henüz indekslenmedi.';
  }
}

function updatedSuffix(lastUpdatedUtc: string | null): string {
  if (!lastUpdatedUtc) return '';
  const date = new Date(lastUpdatedUtc);
  if (Number.isNaN(date.getTime())) return '';
  return ` · ${date.toLocaleString('tr-TR', { dateStyle: 'short', timeStyle: 'short' })}`;
}
