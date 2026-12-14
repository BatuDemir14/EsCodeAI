import { render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import React from 'react';
import { describe, expect, it } from 'vitest';
import type { TodoItem } from '../../../types/todos';
import { TodoListPanel } from './TodoListPanel';

const items: TodoItem[] = [
  { id: '1', content: 'Read the parser', status: 'completed' },
  { id: '2', content: 'Fix the bug', status: 'in_progress' },
  { id: '3', content: '<img src=x onerror=alert(1)> **not markdown**', status: 'pending' }
];

describe('TodoListPanel', () => {
  it('shows progress and every step with its status', () => {
    render(<TodoListPanel items={items} />);

    const panel = screen.getByRole('region', { name: 'Ajanın yapılacaklar listesi' });
    expect(within(panel).getByText('1/3 tamamlandı')).toBeInTheDocument();
    const rows = within(panel).getAllByRole('listitem');
    expect(rows.map((r) => r.textContent)).toEqual([
      'Read the parser (tamamlandı)',
      'Fix the bug (sürüyor)',
      '<img src=x onerror=alert(1)> **not markdown** (bekliyor)'
    ]);
    expect(rows[0]).toHaveClass('todo-completed');
    expect(rows[1]).toHaveClass('todo-in_progress');
  });

  it('renders model-written text as plain text only', () => {
    const { container } = render(<TodoListPanel items={items} />);

    expect(container.querySelector('img')).toBeNull();
    expect(container.querySelector('strong')).toBeNull();
  });

  it('collapses to the header with the current step, and expands again', async () => {
    const user = userEvent.setup();
    render(<TodoListPanel items={items} />);
    const toggle = screen.getByRole('button', { name: /Yapılacaklar/ });
    expect(toggle).toHaveAttribute('aria-expanded', 'true');

    await user.click(toggle);
    expect(toggle).toHaveAttribute('aria-expanded', 'false');
    expect(screen.queryByRole('list')).not.toBeInTheDocument();
    expect(toggle).toHaveTextContent('Fix the bug');

    await user.click(toggle);
    expect(screen.getAllByRole('listitem')).toHaveLength(3);
  });
});
