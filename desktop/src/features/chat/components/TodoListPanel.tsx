import React, { useId, useState } from 'react';
import { CheckCircle2, ChevronDown, ChevronRight, Circle, CircleDot } from 'lucide-react';
import type { TodoItem } from '../../../types/todos';
import { todoProgress } from '../todos';

const STATUS_LABEL: Record<TodoItem['status'], string> = {
  pending: 'bekliyor',
  in_progress: 'sürüyor',
  completed: 'tamamlandı'
};

function StatusIcon({ status }: { status: TodoItem['status'] }) {
  if (status === 'completed') return <CheckCircle2 size={12} color="#4ade80" aria-hidden />;
  if (status === 'in_progress') return <CircleDot size={12} color="#60a5fa" aria-hidden />;
  return <Circle size={12} color="#71717a" aria-hidden />;
}

/**
 * The agent's to-do list, pinned above the composer and collapsible: progress (completed / total) in the
 * header, the steps below. Item text is model output and is rendered as plain text only.
 */
export const TodoListPanel: React.FC<{ items: TodoItem[] }> = ({ items }) => {
  const [collapsed, setCollapsed] = useState(false);
  const listId = useId();
  const { done, total } = todoProgress(items);
  const current = items.find((t) => t.status === 'in_progress');

  return (
    <section className="todo-panel" aria-label="Ajanın yapılacaklar listesi">
      <button
        type="button"
        className="todo-panel-header"
        aria-expanded={!collapsed}
        aria-controls={listId}
        onClick={() => setCollapsed((c) => !c)}
      >
        {collapsed ? <ChevronRight size={12} aria-hidden /> : <ChevronDown size={12} aria-hidden />}
        <span className="todo-panel-title">Yapılacaklar</span>
        <span className="todo-panel-progress">
          {done}/{total} tamamlandı
        </span>
        {collapsed && current ? <span className="todo-panel-current">{current.content}</span> : null}
      </button>
      {!collapsed && (
        <ul id={listId} className="todo-panel-list">
          {items.map((item) => (
            <li key={item.id} className={`todo-item todo-${item.status}`}>
              <StatusIcon status={item.status} />
              <span className="todo-item-text">{item.content}</span>
              <span className="visually-hidden"> ({STATUS_LABEL[item.status] ?? item.status})</span>
            </li>
          ))}
        </ul>
      )}
    </section>
  );
};
