import { fireEvent, render, screen } from '@testing-library/react';
import { describe, expect, it, vi } from 'vitest';
import { makeSettings } from '../../../test/factories';
import { normalizeDomainInput } from '../webDomains';
import { WebFetchDomainSettings } from './WebFetchDomainSettings';

describe('WebFetchDomainSettings', () => {
  it('lists the always-allowed domains and removes one', () => {
    const updateSetting = vi.fn().mockResolvedValue(undefined);
    render(
      <WebFetchDomainSettings
        draft={makeSettings({ webFetchAllowedDomains: ['python.org', 'bbc.co.uk'] })}
        updateSetting={updateSetting}
      />
    );

    expect(screen.getByText('python.org')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'python.org iznini kaldır' }));

    expect(updateSetting).toHaveBeenCalledWith('webFetchAllowedDomains', ['bbc.co.uk']);
  });

  it('adds a typed domain without scheme or path, and rejects junk', () => {
    const updateSetting = vi.fn().mockResolvedValue(undefined);
    render(<WebFetchDomainSettings draft={makeSettings()} updateSetting={updateSetting} />);

    expect(screen.getByText('Her zaman izinli ana makine yok.')).toBeInTheDocument();
    expect(screen.getByText(/Ask ve Plan modları dahil/)).toBeInTheDocument();
    fireEvent.change(screen.getByLabelText('İzinli ana makine ekle'), { target: { value: 'not a domain' } });
    fireEvent.click(screen.getByRole('button', { name: 'Ekle' }));
    expect(screen.getByText(/Geçerli bir ana makine adı girin/)).toBeInTheDocument();

    fireEvent.change(screen.getByLabelText('İzinli ana makine ekle'), {
      target: { value: 'https://Learn.Microsoft.com/en-us/dotnet' }
    });
    fireEvent.click(screen.getByRole('button', { name: 'Ekle' }));
    expect(updateSetting).toHaveBeenCalledWith('webFetchAllowedDomains', ['learn.microsoft.com']);
  });

  it('normalises domain input', () => {
    expect(normalizeDomainInput('*.example.com.')).toBe('example.com');
    expect(normalizeDomainInput('http://example.com:8080/x')).toBe('example.com');
    expect(normalizeDomainInput('localhost')).toBeNull();
    expect(normalizeDomainInput('Bücher.Example')).toBe('bücher.example');
  });
});
