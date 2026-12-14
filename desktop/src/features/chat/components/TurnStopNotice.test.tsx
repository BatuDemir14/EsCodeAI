import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it, vi } from 'vitest';
import { TurnStopNotice } from './TurnStopNotice';

describe('TurnStopNotice', () => {
  it('names the loop that was stopped and offers no automatic continuation', () => {
    const onContinue = vi.fn();
    render(<TurnStopNotice stopReason="repeated_tool_call" modeId="plan" onContinue={onContinue} />);

    expect(screen.getByRole('status')).toHaveAttribute('data-reason', 'repeated_tool_call');
    expect(screen.getByText('Döngü koruması: aynı araç çağrısı tekrarlandı')).toBeVisible();
    expect(screen.queryByRole('button')).not.toBeInTheDocument();
    expect(onContinue).not.toHaveBeenCalled();
  });

  it('"Devam et" appears after a spent budget in a write-capable mode and only acts on a click', async () => {
    const onContinue = vi.fn();
    render(<TurnStopNotice stopReason="round_limit" modeId="agent" onContinue={onContinue} />);

    expect(onContinue).not.toHaveBeenCalled();
    await userEvent.click(screen.getByRole('button', { name: /Devam et/ }));

    expect(onContinue).toHaveBeenCalledTimes(1);
  });

  it('hides "Devam et" in Plan mode, where the plan was already written', () => {
    render(<TurnStopNotice stopReason="round_limit" modeId="plan" onContinue={() => undefined} />);

    expect(screen.getByText('Tur sınırına ulaşıldı')).toBeVisible();
    expect(screen.queryByRole('button')).not.toBeInTheDocument();
  });
});
