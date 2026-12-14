import { fireEvent, render, screen } from '@testing-library/react';
import { describe, expect, it, vi } from 'vitest';
import { makeSettings } from '../../../test/factories';
import { TraceSettings } from './TraceSettings';

describe('TraceSettings', () => {
  it('shows the defaults: 30 days, 50 MB and full request text off', () => {
    render(<TraceSettings draft={makeSettings()} updateSetting={vi.fn()} />);

    expect(screen.getByRole('spinbutton', { name: 'Tur izlerini saklama süresi (gün)' })).toHaveValue(30);
    expect(screen.getByRole('spinbutton', { name: 'Tur izleri için en fazla alan (MB)' })).toHaveValue(50);
    expect(screen.getByRole('checkbox', { name: 'Hata ayıklama için isteklerin tam metnini sakla' })).not.toBeChecked();
  });

  it('clamps the retention and saves the opt-in', () => {
    const updateSetting = vi.fn();
    render(<TraceSettings draft={makeSettings()} updateSetting={updateSetting} />);

    fireEvent.change(screen.getByRole('spinbutton', { name: 'Tur izlerini saklama süresi (gün)' }), {
      target: { value: '900' }
    });
    fireEvent.click(screen.getByRole('checkbox', { name: 'Hata ayıklama için isteklerin tam metnini sakla' }));

    expect(updateSetting).toHaveBeenCalledWith('traceRetentionDays', 365);
    expect(updateSetting).toHaveBeenCalledWith('traceStoreFullRequests', true);
  });
});
