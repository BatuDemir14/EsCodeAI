import { useCallback, useState } from 'react';
import type React from 'react';
import type { PastedImage } from '../types';

function readAsDataUrl(file: File, onLoaded: (dataUrl: string) => void): void {
  const reader = new FileReader();
  reader.onload = () => {
    const dataUrl = typeof reader.result === 'string' ? reader.result : '';
    if (dataUrl) onLoaded(dataUrl);
  };
  reader.readAsDataURL(file);
}

/** Images attached to the composer by paste (Ctrl+V) or drag & drop. */
export function useImageAttachments() {
  const [pastedImages, setPastedImages] = useState<PastedImage[]>([]);

  const onDrop = useCallback((e: React.DragEvent) => {
    e.preventDefault();
    const files = Array.from(e.dataTransfer.files || []);
    files.forEach((file, idx) => {
      if (!file.type.startsWith('image/')) return;
      readAsDataUrl(file, (dataUrl) =>
        setPastedImages((prev) => [
          ...prev,
          { id: `${Date.now()}-drop-${idx}`, name: file.name || `image-${prev.length + 1}.png`, dataUrl }
        ])
      );
    });
  }, []);

  const onPaste = useCallback((e: React.ClipboardEvent) => {
    const items = e.clipboardData?.items;
    if (!items) return;
    for (let i = 0; i < items.length; i++) {
      const item = items[i];
      if (!item.type.startsWith('image/')) continue;
      const file = item.getAsFile();
      if (!file) continue;
      readAsDataUrl(file, (dataUrl) =>
        setPastedImages((prev) => [
          ...prev,
          { id: `${Date.now()}-${i}`, name: file.name || `pasted-image-${prev.length + 1}.png`, dataUrl }
        ])
      );
    }
  }, []);

  const removeImage = useCallback((id: string) => setPastedImages((prev) => prev.filter((x) => x.id !== id)), []);
  const clearImages = useCallback(() => setPastedImages([]), []);

  return { pastedImages, onDrop, onPaste, removeImage, clearImages };
}
