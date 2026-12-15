import type { ChatSession } from './api';

/** Session management fields of a chat session (issue #60). */
export interface SessionManagementFields {
  /** Pinned sessions are listed above the date groups of the history. */
  isPinned?: boolean;
  /** For a fork: the session it was branched from (that one may since be deleted). */
  forkedFromSessionId?: string | null;
}

/** Body of `POST /api/chat/sessions/{id}/fork`. */
export interface ChatForkResult {
  status: 'Forked' | 'SessionNotFound' | 'MessageNotFound';
  /** The new session with its copied messages. */
  session?: ChatSession | null;
  /** Text of the user message the fork starts at, for the composer. */
  prompt?: string | null;
}
