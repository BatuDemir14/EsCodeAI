import React from 'react';
import { clampComposerHeight } from '../composerText';

interface ComposerResizeHandleProps {
  height: number;
  onHeightChange: (height: number) => void;
}

/** Drag handle above the textarea that resizes the composer vertically. */
export const ComposerResizeHandle: React.FC<ComposerResizeHandleProps> = ({ height, onHeightChange }) => (
  // Pointer-only affordance: the textarea itself stays fully usable from the keyboard at any height.
  // eslint-disable-next-line jsx-a11y/no-static-element-interactions
  <div
    title="Yazı alanını büyütmek/küçültmek için yukarı veya aşağı sürükleyin"
    onMouseDown={(e) => {
      e.preventDefault();
      const startY = e.clientY;
      const startH = height;
      document.body.classList.add('resizing-row');
      const onMove = (ev: MouseEvent) => onHeightChange(clampComposerHeight(startH + (startY - ev.clientY)));
      const onUp = () => {
        document.body.classList.remove('resizing-row');
        window.removeEventListener('mousemove', onMove);
        window.removeEventListener('mouseup', onUp);
      };
      window.addEventListener('mousemove', onMove);
      window.addEventListener('mouseup', onUp);
    }}
    style={{
      height: 7,
      marginTop: -6,
      marginBottom: 2,
      cursor: 'ns-resize',
      display: 'flex',
      alignItems: 'center',
      justifyContent: 'center'
    }}
  >
    <span style={{ width: 34, height: 3, borderRadius: 99, background: 'rgba(255,255,255,0.16)' }} />
  </div>
);
