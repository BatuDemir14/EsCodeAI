import React from 'react';
import { Plus, Trash2 } from 'lucide-react';
import { useAgentsStore } from '../store';
import { useDraftState } from '../../../shared/hooks/useDraftState';

export const RulesSection: React.FC = () => {
  const rules = useAgentsStore((s) => s.rules);
  const agents = useAgentsStore.getState();
  const [newRuleName, setNewRuleName] = useDraftState('rules.newName', '');
  const [newRuleContent, setNewRuleContent] = useDraftState('rules.newContent', '');

  return (
    <div>
      <div style={{ fontSize: 11, fontWeight: 700, color: 'var(--text-muted)', marginBottom: 6 }}>
        ACTIVE CODING RULES ({rules.length})
      </div>
      {rules.map((r) => (
        <div key={r.id} className="tool-pill">
          <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
            <strong>{r.name}</strong>
            <div style={{ display: 'flex', gap: 4 }}>
              <input
                type="checkbox"
                checked={r.isEnabled}
                onChange={(e) => agents.saveRule({ ...r, isEnabled: e.target.checked })}
              />
              <button className="icon-btn" aria-label={`Delete rule ${r.name}`} onClick={() => agents.deleteRule(r.id)}>
                <Trash2 size={11} />
              </button>
            </div>
          </div>
          <div style={{ color: 'var(--text-secondary)', marginTop: 3 }}>{r.content}</div>
        </div>
      ))}
      <div style={{ display: 'flex', flexDirection: 'column', gap: 4, marginTop: 6 }}>
        <input
          className="input-field"
          placeholder="New rule title (e.g. Clean Architecture)"
          value={newRuleName}
          onChange={(e) => setNewRuleName(e.target.value)}
        />
        <textarea
          className="input-field"
          rows={2}
          placeholder="Always inject interfaces and write XML docs..."
          value={newRuleContent}
          onChange={(e) => setNewRuleContent(e.target.value)}
        />
        <button
          className="btn"
          onClick={async () => {
            if (!newRuleName.trim() || !newRuleContent.trim()) return;
            await agents.saveRule({
              name: newRuleName.trim(),
              scope: 'global',
              content: newRuleContent.trim(),
              isEnabled: true
            });
            setNewRuleName('');
            setNewRuleContent('');
          }}
        >
          <Plus size={12} /> Add Rule
        </button>
      </div>
    </div>
  );
};
