import { render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { tracesApi } from '../../../services/tracesApi';
import { makeTrace } from '../../../test/traceFixtures';
import { TurnInspectorDialog } from './TurnInspectorDialog';

beforeEach(() => vi.restoreAllMocks());

describe('TurnInspectorDialog', () => {
  it('loads the trace of the message and shows its timeline', async () => {
    const get = vi.spyOn(tracesApi, 'getMessageTrace').mockResolvedValue(makeTrace());
    render(<TurnInspectorDialog messageId="m-1" initialTab="trace" onClose={vi.fn()} />);

    const timeline = await screen.findByRole('list', { name: 'Tur zaman çizelgesi' });
    expect(get).toHaveBeenCalledWith('m-1');
    expect(screen.getByTestId('trace-summary')).toHaveTextContent('Tamamlandı');
    expect(screen.getByTestId('trace-summary')).toHaveTextContent('2 model · 2 araç (1 reddedildi) · 1 yeniden deneme');
    expect(within(timeline).getByText(/RateLimit \(deneme 2\/3/)).toBeInTheDocument();
    expect(within(timeline).getByText(/karar: mod izni/)).toBeInTheDocument();
    expect(within(timeline).getByText(/Kontrol noktası: 3 dosya/)).toBeInTheDocument();
    expect(within(timeline).getByText(/Tur sınırına ulaşıldı/)).toBeInTheDocument();
  });

  it('switches to the context tab with the keyboard and closes on Escape', async () => {
    vi.spyOn(tracesApi, 'getMessageTrace').mockResolvedValue(makeTrace());
    const onClose = vi.fn();
    render(<TurnInspectorDialog messageId="m-1" initialTab="trace" onClose={onClose} />);
    await screen.findByRole('list', { name: 'Tur zaman çizelgesi' });

    screen.getByRole('tab', { name: 'Tur izi' }).focus();
    await userEvent.keyboard('{ArrowRight}');
    expect(screen.getByRole('tab', { name: 'Bağlam' })).toHaveAttribute('aria-selected', 'true');
    expect(screen.getByTestId('context-totals')).toBeInTheDocument();

    await userEvent.keyboard('{Escape}');
    expect(onClose).toHaveBeenCalled();
  });

  it('says so when no trace is stored', async () => {
    vi.spyOn(tracesApi, 'getMessageTrace').mockResolvedValue(null);
    render(<TurnInspectorDialog messageId="old" initialTab="context" onClose={vi.fn()} />);

    expect(await screen.findByText(/kayıtlı tur izi yok/)).toBeInTheDocument();
  });

  it('renders long turns in pages', async () => {
    const many = makeTrace({
      events: Array.from({ length: 400 }, (_, i) => ({ offsetMs: i, type: 'notice', text: `n${i}` }))
    });
    vi.spyOn(tracesApi, 'getMessageTrace').mockResolvedValue(many);
    render(<TurnInspectorDialog messageId="m-1" initialTab="trace" onClose={vi.fn()} />);

    const timeline = await screen.findByRole('list', { name: 'Tur zaman çizelgesi' });
    expect(within(timeline).getAllByRole('listitem')).toHaveLength(150);
    await userEvent.click(screen.getByRole('button', { name: /Daha fazla göster/ }));
    expect(within(timeline).getAllByRole('listitem')).toHaveLength(300);
  });
});
