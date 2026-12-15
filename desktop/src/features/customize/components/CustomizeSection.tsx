import React, { useState } from 'react';
import { ChevronDown, ChevronRight, Plus } from 'lucide-react';

interface CustomizeSectionProps {
  title: string;
  count: number;
  /** Label of the "+" button (also its accessible name); no button without `onAdd`. */
  addLabel?: string;
  onAdd?: () => void;
  /** Shown instead of the rows when `count` is 0 and nothing else is rendered. */
  emptyText: string;
  defaultOpen?: boolean;
  /** Extra header controls (e.g. refresh), rendered before the "+" button. */
  actions?: React.ReactNode;
  children?: React.ReactNode;
}

/** A collapsible group of the customisation panel: header with chevron, title, count and a "+ Yeni" action. */
export const CustomizeSection: React.FC<CustomizeSectionProps> = ({
  title,
  count,
  addLabel,
  onAdd,
  emptyText,
  defaultOpen = true,
  actions,
  children
}) => {
  const [open, setOpen] = useState(defaultOpen);
  const hasContent = React.Children.toArray(children).some(Boolean);
  return (
    <section className="cz-section" data-open={open ? 'true' : 'false'}>
      <div className="cz-section-header">
        <button className="cz-section-toggle" aria-expanded={open} onClick={() => setOpen((v) => !v)}>
          {open ? <ChevronDown size={12} /> : <ChevronRight size={12} />}
          <span className="cz-section-title">{title}</span>
          <span className="cz-count">{count}</span>
        </button>
        <div className="cz-section-actions">
          {actions}
          {onAdd && (
            <button className="icon-btn" title={addLabel} aria-label={addLabel} onClick={onAdd}>
              <Plus size={13} />
            </button>
          )}
        </div>
      </div>
      {open && (
        <div className="cz-section-body">
          {hasContent ? children : null}
          {count === 0 && <div className="cz-empty">{emptyText}</div>}
        </div>
      )}
    </section>
  );
};
