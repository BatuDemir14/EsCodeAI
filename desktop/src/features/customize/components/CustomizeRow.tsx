import React from 'react';

export interface RowAction {
  label: string;
  icon: React.ReactNode;
  onClick: () => void;
  /** Destructive actions are styled red. */
  danger?: boolean;
}

interface CustomizeRowProps {
  icon: React.ReactNode;
  name: string;
  description?: string;
  /** Scope badge, e.g. "proje" / "kullanıcı". */
  badge?: string;
  badgeTone?: 'project' | 'user' | 'warn';
  /** Shown dimmed with an on/off switch when set. */
  enabled?: boolean;
  onToggle?: (enabled: boolean) => void;
  /** Main click (open / edit). */
  onOpen?: () => void;
  actions?: RowAction[];
  /** Extra line under the row (e.g. an approval notice). */
  children?: React.ReactNode;
}

/** One item of a customisation list: icon, name, one-line description (full text in the tooltip), badge, hover actions. */
export const CustomizeRow: React.FC<CustomizeRowProps> = ({
  icon,
  name,
  description,
  badge,
  badgeTone = 'user',
  enabled,
  onToggle,
  onOpen,
  actions = [],
  children
}) => {
  const tooltip = description ? `${name}\n${description}` : name;
  const label = (
    <>
      <span className="cz-row-icon" aria-hidden="true">
        {icon}
      </span>
      <span className="cz-row-text">
        <span className="cz-row-name">{name}</span>
        {description && <span className="cz-row-desc">{description}</span>}
      </span>
    </>
  );
  return (
    <li className="cz-row" data-enabled={enabled === false ? 'false' : 'true'} title={tooltip}>
      <div className="cz-row-main">
        {onOpen ? (
          <button className="cz-row-label" onClick={onOpen}>
            {label}
          </button>
        ) : (
          <div className="cz-row-label">{label}</div>
        )}
        {badge && (
          <span className="cz-badge" data-tone={badgeTone}>
            {badge}
          </span>
        )}
        <div className="cz-row-actions">
          {actions.map((a) => (
            <button
              key={a.label}
              className="icon-btn"
              data-danger={a.danger ? 'true' : undefined}
              title={a.label}
              aria-label={`${a.label}: ${name}`}
              onClick={a.onClick}
            >
              {a.icon}
            </button>
          ))}
          {onToggle && enabled !== undefined && (
            <input
              type="checkbox"
              className="cz-toggle"
              checked={enabled}
              aria-label={`${name} etkin`}
              onChange={(e) => onToggle(e.target.checked)}
            />
          )}
        </div>
      </div>
      {children}
    </li>
  );
};
