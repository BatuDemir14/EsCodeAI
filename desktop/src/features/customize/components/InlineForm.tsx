import React, { useState } from 'react';

interface InlineFormProps {
  title: string;
  submitLabel?: string;
  onSubmit: () => Promise<void>;
  onCancel: () => void;
  /** Validation message; when set, submitting shows it instead of saving. */
  problem?: string | null;
  children: React.ReactNode;
}

/** The small create/edit form shown inside a section; errors from saving are shown in place. */
export const InlineForm: React.FC<InlineFormProps> = ({
  title,
  submitLabel = 'Kaydet',
  onSubmit,
  onCancel,
  problem,
  children
}) => {
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [attempted, setAttempted] = useState(false);
  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    setAttempted(true);
    if (problem || saving) return;
    setSaving(true);
    setError(null);
    try {
      await onSubmit();
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    } finally {
      setSaving(false);
    }
  };
  return (
    <form className="cz-form" onSubmit={submit} aria-label={title}>
      <div className="cz-form-title">{title}</div>
      {children}
      {(error || (attempted && problem)) && (
        <div className="cz-form-error" role="alert">
          {error ?? problem}
        </div>
      )}
      <div className="cz-form-buttons">
        <button type="button" className="btn" onClick={onCancel}>
          Vazgeç
        </button>
        <button type="submit" className="btn btn-primary" disabled={saving}>
          {saving ? 'Kaydediliyor…' : submitLabel}
        </button>
      </div>
    </form>
  );
};
