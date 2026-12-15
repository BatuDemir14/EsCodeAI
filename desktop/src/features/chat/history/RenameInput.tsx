import React, { useEffect, useRef, useState } from 'react';

interface RenameInputProps {
  initial: string;
  /** Called with the new title; resolves to false when it was not stored (the field then stays open). */
  onSave: (title: string) => Promise<boolean>;
  onCancel: () => void;
  className?: string;
}

/** Inline title editor: Enter or leaving the field saves, Escape cancels; an empty title is not accepted. */
export const RenameInput: React.FC<RenameInputProps> = ({ initial, onSave, onCancel, className }) => {
  const [value, setValue] = useState(initial);
  const ref = useRef<HTMLInputElement>(null);
  const done = useRef(false);

  useEffect(() => {
    ref.current?.focus();
    ref.current?.select();
  }, []);

  const save = async () => {
    if (done.current) return;
    const title = value.trim();
    if (!title || title === initial.trim()) {
      done.current = true;
      onCancel();
      return;
    }
    done.current = true;
    if (!(await onSave(title))) done.current = false;
  };

  return (
    <input
      ref={ref}
      className={`chat-rename-input ${className ?? ''}`}
      aria-label="Sohbet adı"
      maxLength={120}
      value={value}
      onChange={(e) => setValue(e.target.value)}
      onClick={(e) => e.stopPropagation()}
      onKeyDown={(e) => {
        e.stopPropagation();
        if (e.key === 'Enter') {
          e.preventDefault();
          void save();
        } else if (e.key === 'Escape') {
          e.preventDefault();
          done.current = true;
          onCancel();
        }
      }}
      onBlur={() => void save()}
    />
  );
};
