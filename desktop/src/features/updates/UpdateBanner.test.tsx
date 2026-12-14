import { act, render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { UpdateStatus, UpdatesBridge } from '../../types/desktopUpdates';
import { useChatStore } from '../chat/store';
import { UpdateBanner } from './UpdateBanner';
import { UpdateSettings } from './UpdateSettings';
import { describeRefusal, describeUpdateStatus } from './updateText';

function installBridge(initial: UpdateStatus, overrides: Partial<UpdatesBridge> = {}) {
  let emit: (s: UpdateStatus) => void = () => {};
  const bridge: UpdatesBridge = {
    getStatus: vi.fn(async () => initial),
    isEnabled: vi.fn(async () => true),
    setEnabled: vi.fn(async () => ({ state: 'disabled', reason: 'disabled-in-settings' }) as UpdateStatus),
    download: vi.fn(async () => ({ ok: true })),
    install: vi.fn(async () => ({ ok: true })),
    onStatus: (listener) => {
      emit = listener;
      return () => {};
    },
    ...overrides
  };
  window.escodeDesktop = {
    isElectron: true,
    openDirectoryDialog: async () => null,
    getBackendUrl: async () => 'http://127.0.0.1:5188',
    updates: bridge
  };
  return { bridge, emit: (s: UpdateStatus) => act(() => emit(s)) };
}

afterEach(() => {
  delete window.escodeDesktop;
  useChatStore.setState({ isStreaming: false });
});

describe('UpdateBanner', () => {
  it('renders nothing outside Electron', () => {
    const { container } = render(<UpdateBanner />);
    expect(container).toBeEmptyDOMElement();
  });

  it('offers a download for an available update and downloads only on click', async () => {
    const { bridge } = installBridge({ state: 'available', version: '1.2.0' });
    render(<UpdateBanner />);

    expect(await screen.findByText('Yeni sürüm mevcut: 1.2.0')).toBeInTheDocument();
    expect(bridge.download).not.toHaveBeenCalled();
    await userEvent.click(screen.getByRole('button', { name: 'İndir' }));
    expect(bridge.download).toHaveBeenCalledTimes(1);
    expect(bridge.install).not.toHaveBeenCalled();
  });

  it('shows download progress, then the restart button', async () => {
    const { bridge, emit } = installBridge({ state: 'downloading', version: '1.2.0', percent: 10 });
    render(<UpdateBanner />);
    expect(await screen.findByText('Güncelleme indiriliyor… %10')).toBeInTheDocument();

    emit({ state: 'ready', version: '1.2.0' });
    await userEvent.click(screen.getByRole('button', { name: 'Yeniden başlat ve güncelle' }));
    expect(bridge.install).toHaveBeenCalledWith(false);
  });

  it('disables the restart while an agent turn streams', async () => {
    useChatStore.setState({ isStreaming: true });
    const { bridge } = installBridge({ state: 'ready', version: '1.2.0' });
    render(<UpdateBanner />);

    const button = await screen.findByRole('button', { name: 'Yeniden başlat ve güncelle' });
    expect(button).toBeDisabled();
    expect(bridge.install).not.toHaveBeenCalled();
  });

  it('explains a refusal from the main process (background jobs)', async () => {
    installBridge(
      { state: 'ready', version: '1.2.0' },
      { install: vi.fn(async () => ({ ok: false, reason: 'background-jobs-running' })) }
    );
    render(<UpdateBanner />);
    await userEvent.click(await screen.findByRole('button', { name: 'Yeniden başlat ve güncelle' }));
    expect(await screen.findByText(/Arka planda çalışan ajan görevleri var/)).toBeInTheDocument();
  });

  it('can be put off with "Sonra"', async () => {
    installBridge({ state: 'available', version: '1.2.0' });
    render(<UpdateBanner />);
    await userEvent.click(await screen.findByRole('button', { name: 'Sonra' }));
    expect(screen.queryByText(/Yeni sürüm/)).not.toBeInTheDocument();
  });
});

describe('UpdateSettings', () => {
  it('toggles the setting through the bridge and shows why updates are off', async () => {
    const { bridge } = installBridge({ state: 'disabled', reason: 'unsigned-win' });
    render(<UpdateSettings />);

    const box = await screen.findByRole('checkbox', { name: 'Otomatik güncellemeleri denetle' });
    expect(box).toBeChecked();
    expect(screen.getByTestId('update-status')).toHaveTextContent(/imzalı değil/);
    await userEvent.click(box);
    expect(bridge.setEnabled).toHaveBeenCalledWith(false);
  });

  it('is hidden outside Electron', () => {
    const { container } = render(<UpdateSettings />);
    expect(container).toBeEmptyDOMElement();
  });
});

describe('update texts', () => {
  it('describes every state and reason in Turkish', () => {
    expect(describeUpdateStatus({ state: 'disabled', reason: 'linux-manual' })).toMatch(/elle kurulur/);
    expect(describeUpdateStatus({ state: 'disabled', reason: 'unsigned-mac' })).toMatch(/Developer ID/);
    expect(describeUpdateStatus({ state: 'up-to-date' })).toBe('EsCode güncel.');
    expect(describeUpdateStatus({ state: 'error', message: 'x' })).toMatch(/denetlenemedi: x/);
    expect(describeRefusal('agent-turn-running')).toMatch(/Ajan yanıt üretirken/);
    expect(describeRefusal('something-new')).toBe('İşlem yapılamadı.');
  });
});
