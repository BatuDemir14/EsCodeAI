import { describe, expect, it } from 'vitest';
import { makeModel } from '../../test/factories';
import { parsePrice, withModelPrice } from './modelPrices';

describe('parsePrice', () => {
  it('reads a price in USD per million tokens, with a decimal point or comma', () => {
    expect(parsePrice('3')).toBe(3);
    expect(parsePrice(' 0.30 ')).toBe(0.3);
    expect(parsePrice('1,25')).toBe(1.25);
    expect(parsePrice('0')).toBe(0);
  });

  it('treats empty text as "price unknown"', () => {
    expect(parsePrice('')).toBeNull();
    expect(parsePrice('   ')).toBeNull();
  });

  it('rejects anything that is not a non-negative number', () => {
    for (const bad of ['-1', 'abc', '1.2.3', '$3', '1e3', 'NaN']) {
      expect(parsePrice(bad)).toBeUndefined();
    }
  });
});

describe('withModelPrice', () => {
  it('changes one price of one model and leaves the rest untouched', () => {
    const models = [makeModel('a', { inputPricePerMTok: 1 }), makeModel('b')];

    const next = withModelPrice(models, 'b', 'outputPricePerMTok', 15);

    expect(next[0]).toBe(models[0]);
    expect(next[1]).toMatchObject({ id: 'b', outputPricePerMTok: 15 });
    expect(withModelPrice(next, 'a', 'inputPricePerMTok', null)[0].inputPricePerMTok).toBeNull();
  });
});
