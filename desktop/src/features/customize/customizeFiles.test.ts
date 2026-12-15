import { describe, expect, it } from 'vitest';
import {
  commandFilePath,
  composeCommandFile,
  composeSkillFile,
  firstRootAddress,
  nameProblem,
  skillLabel,
  skillFilePath
} from './customizeFiles';

describe('customizeFiles', () => {
  it('builds the paths the IDE loads', () => {
    expect(skillFilePath('/PDF-Summary ')).toBe('.escode/skills/pdf-summary/SKILL.md');
    expect(commandFilePath('fix-tests')).toBe('.escode/commands/fix-tests.md');
  });

  it('rejects bad and reserved names', () => {
    expect(nameProblem('ok-name_1', 'skill')).toBeNull();
    expect(nameProblem('', 'skill')).toMatch(/gerekli/);
    expect(nameProblem('../x', 'command')).toMatch(/küçük harf/);
    expect(nameProblem('clear', 'command')).toMatch(/yerleşik/);
    expect(nameProblem('clear', 'rule')).toBeNull();
  });

  it('composes SKILL.md and command files with one-line front matter', () => {
    expect(composeSkillFile('Review', '', 'Line one\nline two', '  # Steps\r\n1. Do it  ')).toBe(
      '---\nname: review\ndescription: Line one line two\n---\n\n# Steps\n1. Do it\n'
    );
    expect(composeSkillFile('/rn-test', 'react-native-test', 'Tests', 'Steps')).toBe(
      '---\nname: react-native-test\ncommand: rn-test\ndescription: Tests\n---\n\nSteps\n'
    );
    expect(composeSkillFile('rn-test', '', 'Tests', 'Steps', 'react-native-test')).toContain('command: rn-test\n');
    expect(composeCommandFile('Fix tests', 'Fix $ARGUMENTS', 'agent')).toBe(
      '---\ndescription: Fix tests\nmode: agent\n---\n\nFix $ARGUMENTS\n'
    );
    expect(composeCommandFile('Fix tests', 'Fix it')).not.toContain('mode:');
  });

  it('labels a skill as /command · Name only when the name adds something', () => {
    expect(skillLabel({ slashCommand: 'rn-test', name: 'React Native Test' })).toBe('/rn-test · React Native Test');
    expect(skillLabel({ slashCommand: 'review', name: 'Review' })).toBe('/review');
    expect(skillLabel({ slashCommand: 'review', name: '' })).toBe('/review');
  });

  it('addresses the first root only when several are open', () => {
    expect(firstRootAddress([{ name: 'app' }], 'a.md')).toBe('a.md');
    expect(firstRootAddress([{ name: 'app' }, { name: 'api' }], 'a.md')).toBe('app:a.md');
  });
});
