import { render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it, vi } from 'vitest';
import { makeModel, makeProvider } from '../../../test/factories';
import { ModelPicker } from './ModelPicker';

const providers = [
  makeProvider({ id: 'local', models: [makeModel('gemma'), makeModel('qwen')] }),
  makeProvider({ id: 'cloud-off', isEnabled: false, models: [makeModel('hidden-model')] }),
  makeProvider({ id: 'bare', models: [], defaultModel: 'fallback-model' }),
  makeProvider({ id: 'empty', models: [], defaultModel: '' })
];

describe('ModelPicker', () => {
  it('lists the models of enabled providers only', () => {
    render(
      <ModelPicker providers={providers} selectedProviderId="local" selectedModelId="qwen" onSelect={() => undefined} />
    );

    const select = screen.getByRole('combobox', { name: 'Aktif LLM Modeli' });
    const options = within(select).getAllByRole('option') as HTMLOptionElement[];

    expect(options.map((o) => o.textContent)).toEqual(['gemma', 'qwen', 'fallback-model']);
    expect(options.map((o) => o.value)).toEqual(['local::gemma', 'local::qwen', 'bare::fallback-model']);
    expect(select).toHaveValue('local::qwen');
    expect(screen.queryByText('hidden-model')).not.toBeInTheDocument();
  });

  it('reports the provider and model of the chosen option', async () => {
    const onSelect = vi.fn();
    render(
      <ModelPicker providers={providers} selectedProviderId="local" selectedModelId="gemma" onSelect={onSelect} />
    );

    await userEvent.selectOptions(screen.getByRole('combobox'), 'bare::fallback-model');

    expect(onSelect).toHaveBeenCalledExactlyOnceWith('bare', 'fallback-model');
  });
});
