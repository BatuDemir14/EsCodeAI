/** Status of one step of the agent's to-do list (the backend `update_todos` tool). */
export type TodoStatus = 'pending' | 'in_progress' | 'completed';

/** One step of the agent's to-do list. `content` is model output: render it as plain text only. */
export interface TodoItem {
  id: string;
  content: string;
  status: TodoStatus;
}
