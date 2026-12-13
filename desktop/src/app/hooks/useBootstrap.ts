import { useEffect } from 'react';
import { bootstrapApp } from '../bootstrap';

export function useBootstrap(): void {
  useEffect(() => {
    void bootstrapApp();
  }, []);
}
