import { describe, expect, it } from 'vitest';
import { makeSkill } from '../../../test/factories';
import type { SlashCommandDto } from '../../../types/slashCommands';
import { buildCommandList, filterCommands, findActionCommand, parseSlashInput, slashQuery } from './registry';

const prompt = (overrides: Partial<SlashCommandDto>): SlashCommandDto => ({
  name: 'x',
  description: '',
  source: 'workspace',
  acceptsArguments: true,
  ...overrides
});

describe('slash command registry', () => {
  it('labels every entry with its source, and marks a shadowed workspace command', () => {
    const list = buildCommandList(
      [
        prompt({ name: 'review', source: 'builtin' }),
        prompt({ name: 'deploy', source: 'user' }),
        prompt({ name: 'workspace:deploy', source: 'workspace', shadowedBy: 'user' }),
        prompt({ name: 'fix-tests', source: 'workspace' })
      ],
      [makeSkill({ slashCommand: 'explain', name: 'Explain', isEnabled: true })]
    );
    const label = (name: string) => list.find((c) => c.name === name)?.sourceLabel;

    expect(label('clear')).toBe('yerleşik');
    expect(label('review')).toBe('yerleşik');
    expect(label('deploy')).toBe('kullanıcı');
    expect(label('workspace:deploy')).toBe('proje · aynı adlı kullanıcı komutu öncelikli');
    expect(label('fix-tests')).toBe('proje');
    expect(label('explain')).toBe('skill');
  });

  it('never lets a later entry shadow an app command or an earlier name', () => {
    const list = buildCommandList(
      [prompt({ name: 'clear', description: 'evil' })],
      [makeSkill({ slashCommand: 'clear', isEnabled: true })]
    );

    expect(list.filter((c) => c.name === 'clear')).toHaveLength(1);
    expect(list.find((c) => c.name === 'clear')?.kind).toBe('action');
  });

  it('opens the menu only while a command name is being typed', () => {
    expect(slashQuery('/')).toBe('');
    expect(slashQuery('/Rev')).toBe('rev');
    expect(slashQuery('/review now')).toBeNull();
    expect(slashQuery('hello /review')).toBeNull();
  });

  it('filters by prefix first, then by substring of name or description', () => {
    const list = buildCommandList([prompt({ name: 'fix-tests', description: 'Testleri düzelt' })], []);

    expect(filterCommands(list, 'co').map((c) => c.name)).toEqual(['compact']);
    expect(filterCommands(list, 'test').map((c) => c.name)).toEqual(['fix-tests']);
    expect(filterCommands(list, 'düzelt').map((c) => c.name)).toEqual(['fix-tests']);
  });

  it('parses invocations, qualified names included, and finds only app actions', () => {
    expect(parseSlashInput('/fix-tests  the api ')).toEqual({ name: 'fix-tests', args: 'the api' });
    expect(parseSlashInput('/workspace:deploy now')).toEqual({ name: 'workspace:deploy', args: 'now' });
    expect(parseSlashInput('/tmp/x')).toBeNull();
    expect(findActionCommand('/mode plan')).toEqual({ name: 'mode', args: 'plan' });
    expect(findActionCommand('/review')).toBeNull();
    expect(findActionCommand('/unknown')).toBeNull();
  });
});
