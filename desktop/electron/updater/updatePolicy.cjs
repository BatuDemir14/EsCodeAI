// When the desktop app may look for, download and install updates. Pure functions, unit tested.

/**
 * The only update source: this repository's GitHub Releases, read by electron-updater over HTTPS from
 * api.github.com / github.com. It is a constant of the app: nothing from the backend, a page, a setting or a release
 * note can change it. Draft and pre-release releases are never offered.
 */
const UPDATE_SOURCE = Object.freeze({ provider: 'github', owner: 'emresoyleriz', repo: 'EsCodeAI' });

/** Environment switch to turn every update check off (CI smoke tests, managed machines). */
const DISABLE_ENV = 'ESCODE_DISABLE_UPDATES';

/**
 * Null when the app may check for updates, otherwise the reason it must not. An update is only ever installed when
 * its code signature is verified against the running app's publisher, so unsigned builds never self-update:
 * - `development`: not a packaged build (source checkout, `electron .`);
 * - `test`: a test runner or the ESCODE_DISABLE_UPDATES switch;
 * - `disabled-in-settings`: the user turned updates off;
 * - `unsigned-mac`: Squirrel.Mac installs only an update signed with the running app's Developer ID, so the app
 *   itself must be Developer ID signed;
 * - `unsigned-win`: electron-updater verifies the installer's Authenticode signature only when the build carries
 *   a publisher name (app-update.yml `publisherName`), and the running app must itself be validly signed;
 * - `linux-manual`: no signature check exists for AppImage / deb updates (checksums only), so Linux updates are
 *   installed by hand from the release page.
 */
function updateCheckBlockReason({
  isPackaged,
  env = {},
  enabled,
  platform,
  macSigned = false,
  winPublisherConfigured = false,
  winSigned = false
}) {
  if (!isPackaged) return 'development';
  if (env[DISABLE_ENV] === '1' || env.VITEST || env.NODE_ENV === 'test') return 'test';
  if (!enabled) return 'disabled-in-settings';
  if (platform === 'darwin') return macSigned ? null : 'unsigned-mac';
  if (platform === 'win32') return winPublisherConfigured && winSigned ? null : 'unsigned-win';
  return 'linux-manual';
}

/**
 * Throws unless `feed` is exactly UPDATE_SOURCE. Generic / S3 / custom feeds, plain-HTTP URLs and other
 * repositories are refused, so a code change that widens the source fails the tests and fails at start-up.
 */
function assertTrustedFeed(feed) {
  const ok =
    feed &&
    typeof feed === 'object' &&
    feed.provider === UPDATE_SOURCE.provider &&
    feed.owner === UPDATE_SOURCE.owner &&
    feed.repo === UPDATE_SOURCE.repo &&
    feed.host === undefined &&
    feed.url === undefined &&
    feed.protocol === undefined &&
    feed.private !== true;
  if (!ok) throw new Error('Refusing an update feed other than the EsCode GitHub Releases.');
  return feed;
}

const FINISHED_JOB_STATUSES = new Set([4, 5, 6, 'Completed', 'Failed', 'Cancelled']);

/** Agent jobs that still run or wait (pending, running, waiting for approval, paused). */
function countActiveJobs(jobs) {
  if (!Array.isArray(jobs)) return 0;
  return jobs.filter((job) => job && !FINISHED_JOB_STATUSES.has(job.status)).length;
}

/** Null when downloading or installing (which restarts the app) is safe now, otherwise why not. */
function installBlockReason({ ready, rendererBusy, activeJobs }) {
  if (!ready) return 'not-ready';
  if (rendererBusy) return 'agent-turn-running';
  if (activeJobs === null || activeJobs === undefined) return 'jobs-unknown';
  if (activeJobs > 0) return 'background-jobs-running';
  return null;
}

module.exports = {
  UPDATE_SOURCE,
  DISABLE_ENV,
  updateCheckBlockReason,
  assertTrustedFeed,
  countActiveJobs,
  installBlockReason
};
