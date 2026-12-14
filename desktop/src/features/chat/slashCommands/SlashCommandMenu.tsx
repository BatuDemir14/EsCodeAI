import React from 'react';
import type { SlashMenu } from './useSlashMenu';

/**
 * The `/` command list above the composer. Focus stays in the input; the highlighted option is announced
 * through `aria-activedescendant`, and a click picks an option the way Tab does.
 */
export const SlashCommandMenu: React.FC<{ menu: SlashMenu }> = ({ menu }) => (
  <ul className="slash-menu" id={menu.listboxId} role="listbox" aria-label="Komutlar">
    {menu.items.map((command, index) => (
      <li
        key={command.name}
        id={menu.optionId(index)}
        role="option"
        aria-selected={index === menu.activeIndex}
        className={`slash-menu-item${index === menu.activeIndex ? ' active' : ''}`}
        // Keep focus in the input: the option is chosen on click, not focused.
        onMouseDown={(e) => e.preventDefault()}
        onMouseEnter={() => menu.setActiveIndex(index)}
        onClick={() => menu.choose(command, false)}
        onKeyDown={() => undefined}
      >
        <span className="slash-menu-name">
          /{command.name}
          {command.argumentHint ? <span className="slash-menu-hint"> {command.argumentHint}</span> : null}
        </span>
        <span className="slash-menu-desc">{command.description}</span>
        <span className="slash-menu-source">{command.sourceLabel}</span>
      </li>
    ))}
  </ul>
);
