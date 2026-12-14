import React from 'react';
import type { HookDto } from '../../../types/hooks';
import { hookArgv } from '../displaySafe';
import { SafeValue } from './SafeValue';

/**
 * The program and each argument of a hook as separate, numbered items exactly as they will be started (never
 * joined into a shell-like line). A user hook with `shell: true` is one item: the line the shell receives.
 */
export const HookArgv: React.FC<{ hook: Pick<HookDto, 'command' | 'args' | 'shell'> }> = ({ hook }) => (
  <ol className="hook-argv" start={0} aria-label={hook.shell ? 'Kabuk komutu' : 'Program ve argümanlar'}>
    {hookArgv(hook).map((value, i) => (
      <li key={i}>
        <SafeValue value={value} isProgram={i === 0 && !hook.shell} />
        {hook.shell ? <span className="hook-argv-note"> (kabukta çalışır)</span> : null}
      </li>
    ))}
  </ol>
);
