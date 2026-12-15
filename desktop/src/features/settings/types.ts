export type SettingsCategory = 'general' | 'models' | 'agents' | 'modes' | 'git' | 'hooks';

export interface ProviderTestResult {
  success: boolean;
  message: string;
  latencyMs: number;
}

export interface FolderEntry {
  name: string;
  fullPath: string;
}

export interface FolderListing {
  currentPath: string;
  parentPath?: string | null;
  directories: FolderEntry[];
  drives: FolderEntry[];
}

export interface SettingsSectionProps {
  draft: import('../../types/api').AppSettings;
  updateSetting: <K extends keyof import('../../types/api').AppSettings>(
    key: K,
    value: import('../../types/api').AppSettings[K]
  ) => Promise<void>;
}
