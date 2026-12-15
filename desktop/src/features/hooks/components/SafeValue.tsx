import React from 'react';
import { toSafeDisplay } from '../displaySafe';

export interface SafeValueProps {
  value: string;
  isProgram?: boolean;
  maxChars?: number;
}

/** A hook definition value shown unambiguously (see toSafeDisplay); hidden characters are highlighted. */
export const SafeValue: React.FC<SafeValueProps> = ({ value, isProgram, maxChars }) => {
  const display = toSafeDisplay(value, { isProgram, maxChars });
  return (
    <code className="hook-safe-value" data-suspicious={display.suspicious ? 'true' : undefined}>
      {display.parts.map((part, i) =>
        part.escaped ? (
          <mark key={i} className="hook-hidden-char">
            {part.text}
          </mark>
        ) : (
          <React.Fragment key={i}>{part.text}</React.Fragment>
        )
      )}
      {display.truncated > 0 && <span className="hook-truncated">…(+{display.truncated} karakter)</span>}
    </code>
  );
};

/** True when any of the values would be flagged by SafeValue. */
export function anySuspicious(values: { value: string; isProgram?: boolean }[]): boolean {
  return values.some((v) => toSafeDisplay(v.value, { isProgram: v.isProgram }).suspicious);
}
