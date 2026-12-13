import React from 'react';
import { Play, Plus, Trash2 } from 'lucide-react';
import { useChatStore } from '../../chat/store';
import { useAgentsStore } from '../store';
import { useDraftState } from '../../../shared/hooks/useDraftState';

export const SkillsSection: React.FC = () => {
  const skills = useAgentsStore((s) => s.skills);
  const agents = useAgentsStore.getState();
  const invokeSkillInChat = (slash: string) => useChatStore.getState().insertIntoPrompt(slash);
  const [newSkillSlash, setNewSkillSlash] = useDraftState('skills.newSlash', '');
  const [newSkillName, setNewSkillName] = useDraftState('skills.newName', '');
  const [newSkillBody, setNewSkillBody] = useDraftState('skills.newBody', '');

  return (
    <div>
      <div style={{ fontSize: 11, fontWeight: 700, color: 'var(--text-muted)', marginBottom: 6 }}>
        SLASH SKILLS ({skills.length})
      </div>
      {skills.map((s) => (
        <div key={s.id} className="tool-pill">
          <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
            <span style={{ color: 'var(--accent)', fontWeight: 700 }}>/{s.slashCommand}</span>
            <div style={{ display: 'flex', gap: 4 }}>
              <button
                className="btn"
                style={{ padding: '1px 6px', fontSize: 10.5 }}
                onClick={() => invokeSkillInChat(s.slashCommand)}
              >
                <Play size={10} /> Use
              </button>
              {!s.id.startsWith('ws-skill-') && (
                <button
                  className="icon-btn"
                  aria-label={`Delete skill ${s.name}`}
                  onClick={() => agents.deleteSkill(s.id)}
                >
                  <Trash2 size={11} />
                </button>
              )}
            </div>
          </div>
          <div style={{ fontWeight: 600, marginTop: 2 }}>{s.name}</div>
          <div style={{ color: 'var(--text-secondary)', fontSize: 11 }}>{s.description}</div>
        </div>
      ))}

      <div style={{ display: 'flex', flexDirection: 'column', gap: 4, marginTop: 6 }}>
        <input
          className="input-field"
          placeholder="slash-command (e.g. sql-optimize)"
          value={newSkillSlash}
          onChange={(e) => setNewSkillSlash(e.target.value)}
        />
        <input
          className="input-field"
          placeholder="Skill Title"
          value={newSkillName}
          onChange={(e) => setNewSkillName(e.target.value)}
        />
        <textarea
          className="input-field"
          rows={2}
          placeholder="Step-by-step SKILL.md instructions..."
          value={newSkillBody}
          onChange={(e) => setNewSkillBody(e.target.value)}
        />
        <button
          className="btn"
          onClick={async () => {
            if (!newSkillSlash.trim() || !newSkillBody.trim()) return;
            await agents.saveSkill({
              slashCommand: newSkillSlash.trim(),
              name: newSkillName.trim() || newSkillSlash.trim(),
              description: 'Custom procedural skill',
              instructionsMarkdown: newSkillBody.trim(),
              isEnabled: true
            });
            setNewSkillSlash('');
            setNewSkillName('');
            setNewSkillBody('');
          }}
        >
          <Plus size={12} /> Add Skill
        </button>
      </div>
    </div>
  );
};
