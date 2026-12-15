import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { JobIsolation, JobReview, JobStatus, type BackgroundJob } from '../../../types/backgroundJobs';
import { useBackgroundJobsStore } from '../backgroundJobsStore';
import { BackgroundJobCard } from './BackgroundJobCard';

const api = vi.hoisted(() => ({
  getJobs: vi.fn(),
  getChanges: vi.fn(),
  merge: vi.fn(),
  keepBranch: vi.fn(),
  discard: vi.fn(),
  cancel: vi.fn(),
  getFile: vi.fn(),
  start: vi.fn(),
  checkRoot: vi.fn()
}));
vi.mock('../../../services/backgroundJobsApi', () => ({ backgroundJobsApi: api }));

function makeJob(overrides: Partial<BackgroundJob> = {}): BackgroundJob {
  return {
    id: 'job1',
    name: 'Testleri düzelt',
    role: 'Arka plan işi',
    taskPrompt: 'Testleri düzelt',
    modeId: 'agent',
    modelId: 'm',
    status: JobStatus.Completed,
    resultSummary: '',
    logs: ['[10:00:00] İş başladı'],
    modifiedFiles: [],
    totalTokens: 120,
    startedAtUtc: '2026-12-14T10:00:00Z',
    isolation: JobIsolation.Worktree,
    rootName: 'api',
    branchName: 'escode/testleri-duzelt-1234abcd',
    baseCommit: 'base',
    resultCommit: 'tip',
    reviewState: JobReview.Open,
    cleanedUp: false,
    ...overrides
  };
}

function renderCard(job: BackgroundJob) {
  return render(<BackgroundJobCard job={job} busy={false} onCancel={vi.fn()} onAnswer={vi.fn()} />);
}

describe('BackgroundJobCard', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    useBackgroundJobsStore.setState({ jobs: [], changes: {}, notices: {}, busy: {} });
    api.getChanges.mockResolvedValue([
      { path: 'src/a.ts', status: 'M', addedLines: 3, removedLines: 1, isBinary: false }
    ]);
    api.getJobs.mockResolvedValue([]);
  });

  it('shows a queued job with a stop button and no review actions', () => {
    renderCard(makeJob({ status: JobStatus.Queued, resultCommit: null }));

    expect(screen.getByRole('status')).toHaveTextContent('Sırada');
    expect(screen.getByRole('button', { name: /Durdur/ })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /uygula/ })).not.toBeInTheDocument();
    expect(screen.getByText('escode/testleri-duzelt-1234abcd')).toBeInTheDocument();
  });

  it('shows the question a running job waits on, with the job named', () => {
    renderCard(
      makeJob({
        status: JobStatus.WaitingForApproval,
        resultCommit: null,
        pendingApproval: {
          approvalId: 'a1',
          kind: 'terminal',
          command: 'npm install',
          workingDirectory: '/data/worktrees/x/job1',
          reason: 'Arka plan işi «Testleri düzelt»: Komut onay bekliyor.',
          expiresAtUtc: '2026-12-14T10:05:00Z'
        }
      })
    );

    expect(screen.getAllByRole('status')[0]).toHaveTextContent('Onay bekliyor');
    expect(screen.getByText('npm install')).toBeInTheDocument();
    expect(screen.getByText(/«Testleri düzelt»/)).toBeInTheDocument();
  });

  it('lists the changed files of a finished job and offers apply, keep and discard', async () => {
    renderCard(makeJob());

    expect(await screen.findByText('src/a.ts')).toBeInTheDocument();
    expect(screen.getByText(/\+3 -1/)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: /Değişiklikleri çalışma klasörüme uygula/ })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: /Dal olarak bırak/ })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: /^At$/ })).toBeInTheDocument();
    expect(api.getChanges).toHaveBeenCalledWith('job1');
  });

  it('asks before applying and sends the reviewed commit', async () => {
    const confirm = vi.spyOn(window, 'confirm').mockReturnValue(true);
    api.merge.mockResolvedValue({ success: false, message: 'Çakışma var', job: null, conflictingFiles: ['src/a.ts'] });
    useBackgroundJobsStore.setState({ jobs: [makeJob()] });
    renderCard(makeJob());

    await userEvent.click(await screen.findByRole('button', { name: /Değişiklikleri çalışma klasörüme uygula/ }));

    expect(confirm).toHaveBeenCalled();
    await waitFor(() => expect(api.merge).toHaveBeenCalledWith('job1', false, 'tip'));
    confirm.mockRestore();
  });

  it('does nothing when the confirmation is declined', async () => {
    const confirm = vi.spyOn(window, 'confirm').mockReturnValue(false);
    renderCard(makeJob());

    await userEvent.click(await screen.findByRole('button', { name: /^At$/ }));

    expect(api.discard).not.toHaveBeenCalled();
    confirm.mockRestore();
  });

  it('shows the conflicting files after a refused apply', async () => {
    useBackgroundJobsStore.setState({
      notices: { job1: { text: 'Çakışma var', conflictingFiles: ['src/a.ts'], isError: true } }
    });
    const { container } = render(
      <BackgroundJobCard
        job={makeJob()}
        notice={useBackgroundJobsStore.getState().notices.job1}
        busy={false}
        onCancel={vi.fn()}
        onAnswer={vi.fn()}
      />
    );

    expect(await screen.findByText('src/a.ts', { selector: 'button *' })).toBeInTheDocument();
    expect(screen.getByRole('alert')).toHaveTextContent('Çakışma var');
    expect(container.querySelector('li code')).toHaveTextContent('src/a.ts');
  });

  it('offers only discard when the safety check failed', async () => {
    renderCard(makeJob({ status: JobStatus.Failed, stopReason: 'tampered' }));

    expect(await screen.findByText(/yalnızca atılabilir/)).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /uygula/ })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /Dal olarak bırak/ })).not.toBeInTheDocument();
    expect(screen.getByRole('button', { name: /^At$/ })).toBeInTheDocument();
  });

  it('shows a decided job as such, without actions', () => {
    renderCard(makeJob({ reviewState: JobReview.Merged, cleanedUp: true }));

    expect(screen.getByRole('status')).toHaveTextContent('Uygulandı');
    expect(screen.queryByRole('button')).not.toBeInTheDocument();
  });

  it('shows an interrupted job as kept for review', async () => {
    renderCard(makeJob({ status: JobStatus.Interrupted }));

    expect(screen.getByRole('status')).toHaveTextContent('Yarıda kaldı');
    expect(await screen.findByRole('button', { name: /^At$/ })).toBeInTheDocument();
  });
});
