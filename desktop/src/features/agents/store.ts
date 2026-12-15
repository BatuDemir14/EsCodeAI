import { create } from 'zustand';
import { apiClient } from '../../services/apiClient';
import type { AgentJob, AgentSkill, CustomRule, McpServerConfig } from '../../types/api';
import { useWorkspaceStore } from '../explorer/store';

/** Inserts a sub-agent job at the front of the list or replaces the existing entry with the same id. */
export function upsertAgentJob(jobs: AgentJob[], job: AgentJob): AgentJob[] {
  const idx = jobs.findIndex((j) => j.id === job.id);
  if (idx >= 0) {
    const next = [...jobs];
    next[idx] = job;
    return next;
  }
  return [job, ...jobs];
}

export interface AgentsState {
  agentJobs: AgentJob[];
  rules: CustomRule[];
  skills: AgentSkill[];
  mcpServers: McpServerConfig[];
  /**
   * Bumped whenever the workspace is refreshed (an agent change landed, a diff was accepted, a file was saved):
   * the customisation lists re-read their files then, so a skill or hook the agent created shows up.
   */
  customizationRevision: number;

  bumpCustomizations: () => void;
  upsertJob: (job: AgentJob) => void;
  cancelJob: (id: string) => Promise<void>;
  saveRule: (rule: Partial<CustomRule>) => Promise<void>;
  deleteRule: (id: string) => Promise<void>;
  saveSkill: (skill: Partial<AgentSkill>) => Promise<void>;
  deleteSkill: (id: string) => Promise<void>;
}

export const useAgentsStore = create<AgentsState>((set) => ({
  agentJobs: [],
  rules: [],
  skills: [],
  mcpServers: [],
  customizationRevision: 0,

  bumpCustomizations: () => set((s) => ({ customizationRevision: s.customizationRevision + 1 })),
  upsertJob: (job) => set((s) => ({ agentJobs: upsertAgentJob(s.agentJobs, job) })),
  cancelJob: async (id) => {
    await apiClient.cancelAgentJob(id);
    set({ agentJobs: await apiClient.getAgentJobs() });
  },
  saveRule: async (rule) => {
    await apiClient.saveRule(rule);
    set({ rules: await apiClient.getRules() });
  },
  deleteRule: async (id) => {
    await apiClient.deleteRule(id);
    set({ rules: await apiClient.getRules() });
  },
  saveSkill: async (skill) => {
    await apiClient.saveSkill(skill);
    set({ skills: await apiClient.getSkills(useWorkspaceStore.getState().workspacePath) });
  },
  deleteSkill: async (id) => {
    await apiClient.deleteSkill(id);
    set({ skills: await apiClient.getSkills(useWorkspaceStore.getState().workspacePath) });
  }
}));
