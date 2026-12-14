import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it, vi } from 'vitest';
import { ThinkingPicker } from './ThinkingPicker';

describe('ThinkingPicker', () => {
  it('shows the current level and reports a new choice', async () => {
    const onSelect = vi.fn();
    render(<ThinkingPicker level="low" onSelect={onSelect} unsupported={false} />);

    const select = screen.getByRole('combobox', { name: 'Thinking / Reasoning Seviyesi' });
    expect(select).toHaveValue('low');
    expect(select).toBeEnabled();

    await userEvent.selectOptions(select, 'high');

    expect(onSelect).toHaveBeenCalledExactlyOnceWith('high');
  });

  it('is disabled at Off for a model that does not support the parameter', () => {
    render(<ThinkingPicker level="high" onSelect={() => undefined} unsupported />);

    const select = screen.getByRole('combobox', { name: 'Thinking / Reasoning Seviyesi' });
    expect(select).toBeDisabled();
    expect(select).toHaveValue('off');
    expect(screen.getByTitle(/desteklemiyor/)).toBeInTheDocument();
  });
});
