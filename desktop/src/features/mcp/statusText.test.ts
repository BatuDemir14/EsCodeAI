import { describe, expect, it } from 'vitest';
import { mcpStateLabel, parsePairs, splitArgs } from './statusText';

describe('mcp status helpers', () => {
  it('labels every state in Turkish', () => {
    expect(mcpStateLabel('Ready').text).toBe('Bağlı');
    expect(mcpStateLabel('Failed').text).toBe('Hata');
    expect(mcpStateLabel('AwaitingApproval').text).toBe('Onay bekliyor');
    expect(mcpStateLabel('Stopped').text).toBe('Kapalı');
  });

  it('splits arguments with quotes and never interprets shell syntax', () => {
    expect(splitArgs(`-y "@scope/server x" '$HOME' ; rm`)).toEqual(['-y', '@scope/server x', '$HOME', ';', 'rm']);
  });

  it('parses NAME=value lines', () => {
    expect(parsePairs('API_TOKEN=abc=def\n\nbad line\nX = 1')).toEqual({ API_TOKEN: 'abc=def', X: '1' });
    expect(parsePairs('Authorization: Bearer x', ':')).toEqual({ Authorization: 'Bearer x' });
  });
});
