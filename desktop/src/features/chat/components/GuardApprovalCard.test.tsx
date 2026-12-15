import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it, vi } from 'vitest';
import { makeApproval } from '../../../test/factories';
import type { GuardedApproval } from '../../../types/approvalGuard';
import { ApprovalPrompt } from './ApprovalPrompt';

const editApproval = (): GuardedApproval => ({
  ...makeApproval({ kind: 'edit', command: 'package.json', workingDirectory: '/ws', reason: 'korumalı içerik' }),
  guard: {
    rules: [
      {
        rule: 'manifest-change',
        text: 'Proje yapılandırma/bağımlılık dosyası değişiyor',
        details: ['package.json: kimlik/sürüm alanları değişebilir']
      }
    ],
    changedLines: ['-  "name": "shop-app",', '+  "name": "cart",'],
    path: 'package.json',
    warning: null
  }
});

const deleteApproval = (): GuardedApproval => ({
  ...makeApproval({ kind: 'delete', command: 'rm -rf src', workingDirectory: '/ws', reason: 'silme' }),
  guard: {
    rules: [{ rule: 'terminal-delete', text: 'Dosya veya klasör silen komut', details: ['rm -rf src'] }],
    changedLines: [],
    warning: 'DİKKAT: Bu komut klasörleri özyinelemeli olarak ya da joker karakterle (*) toplu siler/değiştirir.'
  }
});

describe('Guarded approvals (issue #52)', () => {
  it('shows the file, the rule and the changed lines of a protected edit', () => {
    render(<ApprovalPrompt approval={editApproval()} onResolve={() => undefined} />);

    expect(screen.getByText('Korumalı Değişiklik Onayı Bekleniyor')).toBeInTheDocument();
    expect(screen.getByText('Dosya: package.json')).toBeInTheDocument();
    expect(screen.getByText('Proje yapılandırma/bağımlılık dosyası değişiyor')).toBeInTheDocument();
    const lines = screen.getByLabelText('Değişen satırlar');
    expect(lines).toHaveTextContent('-  "name": "shop-app",', { normalizeWhitespace: false });
    expect(lines).toHaveTextContent('+  "name": "cart",', { normalizeWhitespace: false });
  });

  it('shows a prominent warning for a recursive delete and offers only a one-time approval', async () => {
    const onResolve = vi.fn();
    render(<ApprovalPrompt approval={deleteApproval()} onResolve={onResolve} />);

    expect(screen.getByText('Silme / Üzerine Yazma Onayı Bekleniyor')).toBeInTheDocument();
    expect(screen.getByRole('alert')).toHaveTextContent('özyinelemeli');
    expect(screen.getByText('Dosya veya klasör silen komut')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /Her Zaman/ })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /Bu Oturumda/ })).not.toBeInTheDocument();

    await userEvent.click(screen.getByRole('button', { name: /Bir Kez Onayla/ }));
    expect(onResolve).toHaveBeenCalledExactlyOnceWith('approve');
  });

  it('rejects a guarded approval', async () => {
    const onResolve = vi.fn();
    render(<ApprovalPrompt approval={editApproval()} onResolve={onResolve} />);

    await userEvent.click(screen.getByRole('button', { name: /Reddet/ }));
    expect(onResolve).toHaveBeenCalledExactlyOnceWith('reject');
  });

  it('highlights the changing SQL of a database command in a normal terminal approval', () => {
    const approval: GuardedApproval = {
      ...makeApproval({ command: 'psql -c "UPDATE orders SET status = \'x\' WHERE id = 7"' }),
      guard: {
        rules: [
          {
            rule: 'sql-write',
            text: 'Veritabanında veri değiştiren komut (UPDATE/INSERT/MERGE)',
            details: ['UPDATE tablo: orders; sütunlar: status; koşul (WHERE): id = 7']
          }
        ],
        changedLines: []
      }
    };
    render(<ApprovalPrompt approval={approval} onResolve={() => undefined} />);

    expect(screen.getByText('Terminal Komutu Onayı Bekleniyor')).toBeInTheDocument();
    expect(screen.getByTestId('sql-keyword')).toHaveTextContent('UPDATE');
    expect(screen.getByRole('button', { name: /Çalıştır \(Onayla\)/ })).toBeInTheDocument();
  });
});
