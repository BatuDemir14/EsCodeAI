import { fireEvent, render, screen } from '@testing-library/react';
import { describe, expect, it, vi } from 'vitest';
import { makeSettings } from '../../../test/factories';
import { LoopLimitSettings } from './LoopLimitSettings';

describe('LoopLimitSettings', () => {
  it('shows the documented defaults when the stored settings predate the limits', () => {
    render(<LoopLimitSettings draft={makeSettings()} updateSetting={vi.fn()} />);

    expect(screen.getByLabelText('Tur Başına En Fazla Model Adımı')).toHaveValue(120);
    expect(screen.getByLabelText('Tur Başına En Fazla Araç Çağrısı')).toHaveValue(300);
    expect(screen.getByLabelText('Aynı Araç Çağrısı Tekrar Sınırı')).toHaveValue(3);
    expect(screen.getByLabelText('İlerlemesiz Tur Sınırı')).toHaveValue(5);
    expect(screen.getByLabelText('Reddedilen Araç Çağrısı Sınırı')).toHaveValue(8);
  });

  it('shows stored values', () => {
    render(
      <LoopLimitSettings
        draft={makeSettings({ maxModelRoundsPerTurn: 40, maxDeniedToolCalls: 2 })}
        updateSetting={vi.fn()}
      />
    );

    expect(screen.getByLabelText('Tur Başına En Fazla Model Adımı')).toHaveValue(40);
    expect(screen.getByLabelText('Reddedilen Araç Çağrısı Sınırı')).toHaveValue(2);
  });

  it('keeps every value inside the range the backend accepts', () => {
    const updateSetting = vi.fn();
    render(<LoopLimitSettings draft={makeSettings()} updateSetting={updateSetting} />);

    fireEvent.change(screen.getByLabelText('Tur Başına En Fazla Model Adımı'), { target: { value: '9999' } });
    fireEvent.change(screen.getByLabelText('Tur Başına En Fazla Araç Çağrısı'), { target: { value: '0' } });
    fireEvent.change(screen.getByLabelText('Aynı Araç Çağrısı Tekrar Sınırı'), { target: { value: '1' } });
    fireEvent.change(screen.getByLabelText('İlerlemesiz Tur Sınırı'), { target: { value: '7' } });
    fireEvent.change(screen.getByLabelText('Reddedilen Araç Çağrısı Sınırı'), { target: { value: '' } });

    expect(updateSetting.mock.calls).toEqual([
      ['maxModelRoundsPerTurn', 500],
      ['maxToolCallsPerTurn', 1],
      ['maxRepeatedToolCalls', 2],
      ['maxNoProgressRounds', 7],
      ['maxDeniedToolCalls', 8]
    ]);
  });
});
