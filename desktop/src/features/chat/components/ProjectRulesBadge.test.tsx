import { act, render, screen } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { apiClient } from '../../../services/apiClient';
import { resetStores } from '../../../test/resetStores';
import type { ProjectRuleFile } from '../../../types/api';
import { useWorkspaceStore } from '../../explorer/store';
import { ProjectRulesBadge } from './ProjectRulesBadge';

function file(overrides: Partial<ProjectRuleFile>): ProjectRuleFile {
  return { rootLabel: 'app', relativePath: 'AGENTS.md', tokens: 120, truncated: false, omitted: false, ...overrides };
}

beforeEach(() => {
  vi.restoreAllMocks();
  resetStores();
});

describe('ProjectRulesBadge', () => {
  it('lists the rule files loaded for the workspace', async () => {
    const getProjectRules = vi.spyOn(apiClient, 'getProjectRules').mockResolvedValue({
      files: [file({}), file({ relativePath: '.escode/rules/style.md', tokens: 40 })],
      truncated: false,
      maxTotalTokens: 6000
    });
    useWorkspaceStore.setState({ workspacePath: '/ws/app' });

    render(<ProjectRulesBadge />);

    const badge = await screen.findByTestId('project-rules');
    expect(getProjectRules).toHaveBeenCalledExactlyOnceWith('/ws/app');
    expect(badge).toHaveTextContent('Kurallar 2');
    expect(badge.title).toContain('AGENTS.md — ~120 token');
    expect(badge.title).toContain('.escode/rules/style.md — ~40 token');
  });

  it('says when the rules were cut and which file was left out', async () => {
    vi.spyOn(apiClient, 'getProjectRules').mockResolvedValue({
      files: [file({ tokens: 6000, truncated: true }), file({ relativePath: 'CLAUDE.md', tokens: 0, omitted: true })],
      truncated: true,
      maxTotalTokens: 6000
    });
    useWorkspaceStore.setState({ workspacePath: '/ws/app' });

    render(<ProjectRulesBadge />);

    const badge = await screen.findByTestId('project-rules');
    expect(badge).toHaveTextContent('Kurallar 1 (kırpıldı)');
    expect(badge.title).toContain('AGENTS.md — ~6000 token (kırpıldı)');
    expect(badge.title).toContain('CLAUDE.md — sınır dolduğu için eklenmedi');
    expect(badge.title).toContain('6000 token sınırı aşıldı');
  });

  it('asks for the rule files of every root when several roots are open', async () => {
    const byPath = vi.spyOn(apiClient, 'getProjectRules');
    const byWorkspace = vi.spyOn(apiClient, 'getProjectRulesForWorkspace').mockResolvedValue({
      files: [file({ rootLabel: 'api' }), file({ rootLabel: 'mobil', relativePath: 'CLAUDE.md' })],
      truncated: false,
      maxTotalTokens: 6000
    });
    useWorkspaceStore.setState({
      workspacePath: '/ws/api',
      workspaceId: 'ws-1',
      roots: [
        { id: 'r1', name: 'api', path: '/ws/api' },
        { id: 'r2', name: 'mobil', path: '/ws/mobil' }
      ]
    });

    render(<ProjectRulesBadge />);

    const badge = await screen.findByTestId('project-rules');
    expect(byWorkspace).toHaveBeenCalledExactlyOnceWith('ws-1');
    expect(byPath).not.toHaveBeenCalled();
    expect(badge.getAttribute('title')).toContain('api/AGENTS.md');
    expect(badge.getAttribute('title')).toContain('mobil/CLAUDE.md');
  });

  it('renders nothing when the workspace has no rule files or none is open', async () => {
    const getProjectRules = vi
      .spyOn(apiClient, 'getProjectRules')
      .mockResolvedValue({ files: [], truncated: false, maxTotalTokens: 6000 });

    const { rerender } = render(<ProjectRulesBadge />);
    expect(getProjectRules).not.toHaveBeenCalled();

    await act(async () => {
      useWorkspaceStore.setState({ workspacePath: '/ws/empty' });
      rerender(<ProjectRulesBadge />);
    });
    expect(getProjectRules).toHaveBeenCalledExactlyOnceWith('/ws/empty');

    expect(screen.queryByTestId('project-rules')).not.toBeInTheDocument();
  });
});
