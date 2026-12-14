import { describe, expect, it } from 'vitest';
import { makeDiagnostic } from '../../test/factories';
import { MONACO_MARKER_SEVERITY, toMarkers } from './markers';

describe('toMarkers', () => {
  it('maps position, message, source, code and every severity', () => {
    const markers = toMarkers([
      makeDiagnostic(),
      makeDiagnostic({ severity: 'warning', code: null, source: null }),
      makeDiagnostic({ severity: 'information' }),
      makeDiagnostic({ severity: 'hint' })
    ]);

    expect(markers[0]).toEqual({
      severity: MONACO_MARKER_SEVERITY.Error,
      message: "Type 'string' is not assignable to type 'number'.",
      startLineNumber: 3,
      startColumn: 7,
      endLineNumber: 3,
      endColumn: 12,
      source: 'typescript',
      code: '2322'
    });
    expect(markers[1]).not.toHaveProperty('code');
    expect(markers[1]).not.toHaveProperty('source');
    expect(markers.map((m) => m.severity)).toEqual([8, 4, 2, 1]);
  });

  it('uses the severity values of the Monaco instance it is given', () => {
    const [m] = toMarkers([makeDiagnostic({ severity: 'warning' })], { Hint: 10, Info: 20, Warning: 40, Error: 80 });
    expect(m.severity).toBe(40);
  });

  it('widens an empty or inverted range to one character', () => {
    const [empty, inverted] = toMarkers([
      makeDiagnostic({ line: 4, column: 2, endLine: 4, endColumn: 2 }),
      makeDiagnostic({ line: 6, column: 5, endLine: 2, endColumn: 1 })
    ]);
    expect(empty).toMatchObject({ startLineNumber: 4, startColumn: 2, endLineNumber: 4, endColumn: 3 });
    expect(inverted).toMatchObject({ startLineNumber: 6, startColumn: 5, endLineNumber: 6, endColumn: 6 });
  });
});
