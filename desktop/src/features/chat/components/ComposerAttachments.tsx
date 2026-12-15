import React from 'react';
import { X } from 'lucide-react';
import type { PastedImage } from '../types';

interface ComposerAttachmentsProps {
  attachedFiles: string[];
  pastedImages: PastedImage[];
  onRemoveFile: (relativePath: string) => void;
  onRemoveImage: (id: string) => void;
}

/** Chips for the files and images attached to the draft. */
export const ComposerAttachments: React.FC<ComposerAttachmentsProps> = ({
  attachedFiles,
  pastedImages,
  onRemoveFile,
  onRemoveImage
}) => {
  if (attachedFiles.length === 0 && pastedImages.length === 0) return null;
  return (
    <div style={{ display: 'flex', gap: 6, flexWrap: 'wrap', alignItems: 'center' }}>
      {attachedFiles.map((f) => (
        <span key={f} className="chip" style={{ fontSize: 11 }}>
          @{f.split('/').pop()}
          <X size={10} style={{ cursor: 'pointer' }} onClick={() => onRemoveFile(f)} />
        </span>
      ))}
      {pastedImages.map((img) => (
        <span key={img.id} className="chip" style={{ fontSize: 11, gap: 5, padding: '2px 6px' }}>
          <img
            src={img.dataUrl}
            alt={img.name}
            style={{ width: 18, height: 18, objectFit: 'cover', borderRadius: 3 }}
          />
          {img.name}
          <X size={10} style={{ cursor: 'pointer' }} onClick={() => onRemoveImage(img.id)} />
        </span>
      ))}
    </div>
  );
};
