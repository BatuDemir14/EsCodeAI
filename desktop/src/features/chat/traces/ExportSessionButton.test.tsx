import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { tracesApi } from '../../../services/tracesApi';
import { ExportSessionButton } from './ExportSessionButton';

const files = { fileBaseName: 'escode-oturum-s1', json: '{"schemaVersion":1}', markdown: '# Özet' };

beforeEach(() => vi.restoreAllMocks());
afterEach(() => {
  delete window.escodeDesktop;
});

describe('ExportSessionButton', () => {
  it('saves the redacted export through the desktop save dialog', async () => {
    vi.spyOn(tracesApi, 'exportSession').mockResolvedValue(files);
    const save = vi.fn().mockResolvedValue('/tmp/x.json');
    window.escodeDesktop = {
      isElectron: true,
      openDirectoryDialog: vi.fn(),
      getBackendUrl: vi.fn(),
      exportFiles: { save }
    };
    render(<ExportSessionButton sessionId="s1" />);

    await userEvent.click(screen.getByRole('button', { name: 'Oturumu dışa aktar' }));

    expect(tracesApi.exportSession).toHaveBeenCalledWith('s1');
    expect(save).toHaveBeenCalledWith(files);
    expect(await screen.findByText('Oturum dışa aktarıldı.')).toBeInTheDocument();
  });

  it('reports a cancelled dialog and a failed export', async () => {
    const save = vi.fn().mockResolvedValue(null);
    window.escodeDesktop = {
      isElectron: true,
      openDirectoryDialog: vi.fn(),
      getBackendUrl: vi.fn(),
      exportFiles: { save }
    };
    vi.spyOn(tracesApi, 'exportSession').mockResolvedValueOnce(files).mockRejectedValueOnce(new Error('HTTP 500'));
    render(<ExportSessionButton sessionId="s1" />);

    await userEvent.click(screen.getByRole('button', { name: 'Oturumu dışa aktar' }));
    expect(await screen.findByText('Dışa aktarma iptal edildi.')).toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: 'Oturumu dışa aktar' }));
    expect(await screen.findByText('Dışa aktarılamadı: HTTP 500')).toBeInTheDocument();
  });

  it('is disabled without a session', () => {
    render(<ExportSessionButton sessionId={null} />);
    expect(screen.getByRole('button', { name: 'Oturumu dışa aktar' })).toBeDisabled();
  });
});
