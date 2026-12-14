import { fireEvent, render, screen } from '@testing-library/react';
import { describe, expect, it, vi } from 'vitest';
import type { McpApprovalRequest, McpServerStatus } from '../../../types/mcp';
import { ApprovalPrompt } from '../../chat/components/ApprovalPrompt';
import { useMcpStore } from '../store';
import { McpServerCard } from './McpServerCard';
import { McpWorkspaceApproval } from './McpWorkspaceApproval';

const approval: McpApprovalRequest = {
  transport: 'stdio',
  command: './bin/server',
  resolvedExecutable: '/repo/bin/server',
  runsProjectFile: true,
  args: ['--port', '1'],
  env: [{ name: 'API_TOKEN', value: 'project-value' }],
  url: '',
  headers: [],
  configPath: '/repo/.mcp.json',
  fingerprint: 'fp1',
  previousPoliciesReset: true
};

describe('MCP panel', () => {
  it('shows exactly what a workspace server would run, with values from the project', () => {
    const onApprove = vi.fn();
    render(<McpWorkspaceApproval approval={approval} busy={false} onApprove={onApprove} />);

    expect(screen.getByText(/Çalışacak dosya: \/repo\/bin\/server/)).toBeInTheDocument();
    expect(screen.getByText(/projenin kendi dosyasını çalıştırır/)).toBeInTheDocument();
    expect(screen.getByText(/API_TOKEN = project-value/)).toBeInTheDocument();
    expect(screen.getByText(/önceki araç izinleri sıfırlandı/)).toBeInTheDocument();
    fireEvent.click(screen.getByText(/Bu komutu onayla/));
    expect(onApprove).toHaveBeenCalled();
  });

  it('renders server-provided tool text as plain text and shows errors', () => {
    const status: McpServerStatus = {
      key: 'k1',
      name: 'test',
      source: 'user',
      transport: 'stdio',
      isEnabled: true,
      state: 'Failed',
      error: 'Başlatma zaman aşımı',
      tools: [
        {
          name: 'echo',
          exposedName: 'mcp__test__echo',
          description: '<img src=x onerror=alert(1)>',
          approval: 'ask',
          readOnly: false,
          skippedReason: null
        }
      ],
      restartCount: 0,
      workspaceRoot: null,
      approval: null
    };
    const restart = vi.fn().mockResolvedValue(undefined);
    useMcpStore.setState({ restart });
    const { container } = render(<McpServerCard status={status} />);

    expect(screen.getByText('Hata')).toBeInTheDocument();
    expect(screen.getByText('Başlatma zaman aşımı')).toBeInTheDocument();
    fireEvent.click(screen.getByText(/Araçlar/));
    expect(screen.getByText('<img src=x onerror=alert(1)>')).toBeInTheDocument();
    expect(container.querySelector('img')).toBeNull();
    fireEvent.click(screen.getByText(/Yeniden başlat/));
    expect(restart).toHaveBeenCalledWith('k1');
  });

  it('offers a session approval for MCP tool calls only', () => {
    const onResolve = vi.fn();
    const { rerender } = render(
      <ApprovalPrompt
        approval={{
          approvalId: 'a',
          command: 'mcp__test__echo {}',
          workingDirectory: 'test',
          reason: 'r',
          kind: 'mcp'
        }}
        onResolve={onResolve}
      />
    );
    expect(screen.getByText('MCP Aracı Onayı Bekleniyor')).toBeInTheDocument();
    fireEvent.click(screen.getByText(/Bu Oturumda İzin Ver/));
    expect(onResolve).toHaveBeenCalledWith('allow_session');

    rerender(
      <ApprovalPrompt
        approval={{ approvalId: 'b', command: 'npm i', workingDirectory: '/w', reason: 'r' }}
        onResolve={onResolve}
      />
    );
    expect(screen.queryByText(/Bu Oturumda İzin Ver/)).toBeNull();
  });
});
