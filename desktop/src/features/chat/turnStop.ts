/** What the chat shows when the backend stopped a turn early. */
export interface TurnStopInfo {
  title: string;
  hint: string;
  /** True when sending "Devam et" is a sensible next step (a budget ran out, nothing is stuck). */
  canContinue: boolean;
}

const STOP_INFO: Record<string, TurnStopInfo> = {
  round_limit: {
    title: 'Tur sınırına ulaşıldı',
    hint: 'Bu turda izin verilen model adımı sayısı doldu. Kalan iş için devam edebilirsiniz.',
    canContinue: true
  },
  tool_call_limit: {
    title: 'Araç çağrısı sınırına ulaşıldı',
    hint: 'Bu turda izin verilen araç çağrısı sayısı doldu. Kalan iş için devam edebilirsiniz.',
    canContinue: true
  },
  repeated_tool_call: {
    title: 'Döngü koruması: aynı araç çağrısı tekrarlandı',
    hint: 'Model aynı çağrıyı yineleyip durdu. İsteği daha açık yazmak veya farklı bir model denemek yardımcı olabilir.',
    canContinue: false
  },
  repeated_failure: {
    title: 'Döngü koruması: aynı hata tekrarlandı',
    hint: 'Aynı komut birebir aynı hatayı üretti. Hata çıktısını inceleyip isteği buna göre yönlendirin.',
    canContinue: false
  },
  tool_failures: {
    title: 'Döngü koruması: araç çağrıları art arda başarısız oldu',
    hint: 'Model başarısız çağrıları yinelemeyi sürdürdü. Araç sonuçlarını inceleyin.',
    canContinue: false
  },
  denied_tools: {
    title: 'Döngü koruması: izin verilmeyen araçlar çağrıldı',
    hint: 'Model bu kipte izin verilmeyen araçları çağırmayı sürdürdü. Gerekirse kipi değiştirin.',
    canContinue: false
  },
  file_oscillation: {
    title: 'Döngü koruması: aynı dosya tekrar tekrar yazıldı',
    hint: 'Model bir dosyayı aynı içeriklere geri döndürüp durdu. Değişiklikleri inceleyin.',
    canContinue: false
  },
  no_progress: {
    title: 'İlerleme durdu',
    hint: 'Son turlarda yeni bir sonuç üretilmedi. İsteği daraltmak yardımcı olabilir.',
    canContinue: false
  },
  plan_not_executed: {
    title: 'Plan duraklatıldı',
    hint: 'Model onaylanan plan için dosya yazmadı. Planı yeniden uygulamayı veya farklı bir model denemeyi düşünün.',
    canContinue: false
  },
  empty_response: {
    title: 'Model boş yanıt döndürdü',
    hint: 'Yanıt metni üretilmedi. İsteği yeniden gönderebilir veya farklı bir model deneyebilirsiniz.',
    canContinue: false
  }
};

const UNKNOWN_STOP: TurnStopInfo = {
  title: 'Tur erken durduruldu',
  hint: 'Arka uç bu turu tamamlanmadan durdurdu. Ayrıntı yanıt metnindedir.',
  canContinue: false
};

/** Text for a `done.stopReason`; null when the turn ended on its own. Unknown reasons get a generic text. */
export function describeTurnStop(stopReason: string | null | undefined): TurnStopInfo | null {
  if (!stopReason) return null;
  return STOP_INFO[stopReason] ?? UNKNOWN_STOP;
}

/** Modes whose turn already delivered its answer when a budget ran out: continuing would only start over. */
export function canContinueAfterStop(info: TurnStopInfo, modeId: string): boolean {
  return info.canContinue && modeId !== 'plan' && modeId !== 'ask';
}
