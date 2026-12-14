import type {
  ContextBreakdown,
  ModelCallTrace,
  ToolCallTrace,
  TurnTraceEvent,
  TurnTraceRecord
} from '../../../types/traces';

/** Turkish names of the parts of a model request (see ContextComponentKeys in the backend). */
export const COMPONENT_LABEL: Record<string, string> = {
  system_prompt: 'Sistem istemi',
  project_rules: 'Proje kuralları',
  code_map: 'Kod indeksi haritası',
  tool_definitions: 'Araç tanımları',
  summary: 'Özet',
  history: 'Geçmiş mesajlar',
  system_per_turn: 'Tura özgü sistem metni',
  workspace_context: 'Çalışma alanı bağlamı',
  current_message: 'Mevcut mesaj',
  turn_messages: 'Bu turdaki model yanıtları',
  tool_results: 'Araç sonuçları'
};

export const COMPONENT_COLOR: Record<string, string> = {
  system_prompt: '#6366f1',
  project_rules: '#8b5cf6',
  code_map: '#a855f7',
  tool_definitions: '#0ea5e9',
  summary: '#14b8a6',
  history: '#22c55e',
  system_per_turn: '#eab308',
  workspace_context: '#f97316',
  current_message: '#ef4444',
  turn_messages: '#ec4899',
  tool_results: '#f43f5e'
};

/** Who refused a tool call (ToolDecisionSources in the backend). */
export const DECIDED_BY_LABEL: Record<string, string> = {
  unknown_tool: 'bilinmeyen araç',
  mode_policy: 'mod izni',
  invalid_arguments: 'geçersiz argüman',
  plan_guard: 'plan koruması',
  hook: 'PreToolUse hook',
  command_denylist: 'komut yasak listesi',
  user_terminal: 'kullanıcı reddetti (terminal)',
  user_mcp: 'kullanıcı reddetti (MCP)',
  web_approval: 'web onayı',
  tool_guard: 'araç koruması'
};

export const TURN_OUTCOME_LABEL: Record<string, string> = {
  completed: 'Tamamlandı',
  cancelled: 'Durduruldu',
  error: 'Hata',
  blocked: 'Hook engelledi',
  interrupted: 'Yarıda kesildi'
};

export const CALL_OUTCOME_LABEL: Record<string, string> = {
  text: 'yanıt',
  tool_calls: 'araç çağrısı',
  error: 'hata',
  cancelled: 'durduruldu',
  ok: 'başarılı',
  denied: 'reddedildi'
};

export const EVENT_LABEL: Record<string, string> = {
  compaction_start: 'Özetleme başladı',
  compaction: 'Özetlendi',
  compaction_failed: 'Özetleme başarısız',
  checkpoint: 'Kontrol noktası',
  notice: 'Bildirim',
  thinking_unsupported: 'Düşünme desteklenmiyor',
  hook: 'Hook',
  approval_requested: 'Onay istendi',
  error: 'Hata',
  stop: 'Durma nedeni'
};

const numberFormat = new Intl.NumberFormat('tr-TR');

export function formatTokens(n: number | null | undefined): string {
  return numberFormat.format(n ?? 0);
}

export function formatMs(ms: number | null | undefined): string {
  if (ms === null || ms === undefined) return '—';
  if (ms < 1000) return `${ms} ms`;
  return `${(ms / 1000).toLocaleString('tr-TR', { maximumFractionDigits: 1 })} sn`;
}

export function formatCost(usd: number | null | undefined): string {
  if (usd === null || usd === undefined) return 'maliyet bilinmiyor';
  return `$${usd < 0.01 ? usd.toFixed(4) : usd.toFixed(2)}`;
}

export function percent(part: number, whole: number): string {
  if (!whole) return '0';
  return ((part / whole) * 100).toLocaleString('tr-TR', { maximumFractionDigits: 1 });
}

export type TimelineRow =
  | { kind: 'model'; offset: number; call: ModelCallTrace }
  | { kind: 'tool'; offset: number; tool: ToolCallTrace }
  | { kind: 'event'; offset: number; event: TurnTraceEvent };

/** Model calls, tool calls and events of a turn in the order they started. */
export function buildTimeline(trace: TurnTraceRecord): TimelineRow[] {
  const rows: TimelineRow[] = [
    ...trace.modelCalls.map((call) => ({ kind: 'model' as const, offset: call.startOffsetMs, call })),
    ...trace.toolCalls.map((tool) => ({ kind: 'tool' as const, offset: tool.startOffsetMs, tool })),
    ...trace.events.map((event) => ({ kind: 'event' as const, offset: event.offsetMs, event }))
  ];
  const rank = { model: 0, tool: 1, event: 2 } as const;
  return rows.sort((a, b) => a.offset - b.offset || rank[a.kind] - rank[b.kind]);
}

/** The model calls that have a context breakdown. */
export function measuredCalls(trace: TurnTraceRecord): (ModelCallTrace & { context: ContextBreakdown })[] {
  return trace.modelCalls.filter((c): c is ModelCallTrace & { context: ContextBreakdown } => !!c.context);
}
