/** One entry of `git stash list` (`GET /git/stashes`), newest first. */
export interface GitStashEntry {
  /** `stash@{n}` */
  ref: string;
  index: number;
  message: string;
  /** Branch the stash was made on; empty when git did not record one. */
  branch: string;
  relativeDate: string;
}

/** What a git write endpoint reports on success. */
export interface GitCommandOutput {
  success: boolean;
  output: string;
}
