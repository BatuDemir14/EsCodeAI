import { render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it } from 'vitest';
import { makeTrace } from '../../../test/traceFixtures';
import { ContextPanel } from './ContextPanel';

describe('ContextPanel', () => {
  it('shows the parts of the request, the cacheable share and the share of the context window', () => {
    render(<ContextPanel trace={makeTrace()} />);

    expect(screen.getByTestId('context-totals')).toHaveTextContent('1.000 token');
    expect(screen.getByTestId('context-totals')).toHaveTextContent('%10');
    expect(screen.getByText(/Önbelleklenebilir: 900 \(%90\)/)).toBeInTheDocument();
    const rows = within(screen.getByRole('table')).getAllByRole('row').slice(1);
    expect(rows.map((r) => r.getAttribute('data-key'))).toEqual([
      'system_prompt',
      'tool_definitions',
      'history',
      'current_message'
    ]);
    expect(within(rows[3]).getByText('tura özgü')).toBeInTheDocument();
    expect(screen.getByRole('img', { name: /Bağlam dağılımı: Sistem istemi 600/ })).toBeInTheDocument();
  });

  it('lets the user pick another model call of the turn', async () => {
    render(<ContextPanel trace={makeTrace()} />);

    await userEvent.selectOptions(screen.getByRole('combobox', { name: 'Model çağrısı' }), '1');

    expect(screen.getByText('Araç sonuçları')).toBeInTheDocument();
    expect(screen.getByTestId('context-totals')).toHaveTextContent('1.100 token');
  });

  it('explains when nothing was measured', () => {
    render(<ContextPanel trace={makeTrace({ modelCalls: [] })} />);
    expect(screen.getByText(/bağlam dağılımı kaydedilmemiş/)).toBeInTheDocument();
  });
});
