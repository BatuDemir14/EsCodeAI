import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { apiClient } from '../../../services/apiClient';
import { makeRoot, makeSkill } from '../../../test/factories';
import { useAgentsStore } from '../../agents/store';
import { useWorkspaceStore } from '../../explorer/store';
import { SkillsList } from './SkillsList';

describe('SkillsList', () => {
  const refresh = vi.fn().mockResolvedValue(undefined);

  beforeEach(() => {
    useWorkspaceStore.setState({ workspaceId: '', workspacePath: '/ws/app', roots: [makeRoot('app')], refresh });
    useAgentsStore.setState({
      skills: [
        makeSkill({ id: 'sk-1', slashCommand: 'review', description: 'Reviews a change.', source: 'user' }),
        makeSkill({
          id: 'ws-skill-pdf',
          slashCommand: 'pdf',
          description: 'Summarises PDFs.',
          source: 'workspace',
          filePath: '.escode/skills/pdf/SKILL.md'
        })
      ]
    });
  });

  afterEach(() => vi.restoreAllMocks());

  it('shows one row per skill with its scope', () => {
    render(<SkillsList />);

    expect(screen.getByText('/review')).toBeInTheDocument();
    expect(screen.getByText('/pdf')).toBeInTheDocument();
    expect(screen.getByText('Summarises PDFs.')).toBeInTheDocument();
    expect(screen.getByText('proje')).toBeInTheDocument();
    expect(screen.getByText('kullanıcı')).toBeInTheDocument();
  });

  it('creates a project skill as .escode/skills/<name>/SKILL.md', async () => {
    const user = userEvent.setup();
    vi.spyOn(apiClient, 'readFile').mockRejectedValue(new Error('not found'));
    const write = vi.spyOn(apiClient, 'writeFile').mockResolvedValue({ saved: true, path: '' });
    render(<SkillsList />);

    await user.click(screen.getByRole('button', { name: 'Yeni skill' }));
    await user.type(screen.getByLabelText('Slash adı'), 'Api-Docs');
    await user.type(screen.getByLabelText('Skill açıklaması'), 'Writes API docs.');
    await user.type(screen.getByLabelText('Skill talimatları'), '1. Read the controllers.');
    await user.click(screen.getByRole('button', { name: 'Kaydet' }));

    await waitFor(() =>
      expect(write).toHaveBeenCalledWith(
        '/ws/app',
        '.escode/skills/api-docs/SKILL.md',
        '---\nname: api-docs\ndescription: Writes API docs.\n---\n\n1. Read the controllers.\n'
      )
    );
    expect(refresh).toHaveBeenCalled();
  });

  it('refuses a name that is already taken', async () => {
    const user = userEvent.setup();
    const write = vi.spyOn(apiClient, 'writeFile');
    render(<SkillsList />);

    await user.click(screen.getByRole('button', { name: 'Yeni skill' }));
    await user.type(screen.getByLabelText('Slash adı'), 'pdf');
    await user.type(screen.getByLabelText('Skill açıklaması'), 'x');
    await user.type(screen.getByLabelText('Skill talimatları'), 'y');
    await user.click(screen.getByRole('button', { name: 'Kaydet' }));

    expect(await screen.findByRole('alert')).toHaveTextContent('zaten var');
    expect(write).not.toHaveBeenCalled();
  });

  it('shows an empty state and collapses', async () => {
    const user = userEvent.setup();
    useAgentsStore.setState({ skills: [] });
    render(<SkillsList />);

    expect(screen.getByText(/Skill yok/)).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: /Skill'ler/ }));
    expect(screen.queryByText(/Skill yok/)).not.toBeInTheDocument();
  });
});
