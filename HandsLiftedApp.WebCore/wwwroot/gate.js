// The page's front door: nothing of the editor shows until the user is signed in AND the server's data has loaded.
//
// body[data-stage] is one of
//   starting - the page is starting (runtime, restoring a saved sign-in)
//   login    - the sign-in form
//   loading  - signed in; loading songs and themes, plans, media, one step at a time with its progress
//   ready    - the editor (tabs, preview) is shown
// CSS does the showing and hiding (style.css, "gate"); this file only moves between stages.
//
// steps: [{ label, run() -> Promise<string> }]; run resolves a short summary shown beside the label ("2 songs, 3 themes").
// A failed step shows its error with Retry (runs the steps again) and Sign out.

const $ = id => document.getElementById(id);

export const progressText = (state, detail = '') => ({
  waiting: 'waiting',
  loading: 'loading...',
  done: detail ? `done (${detail})` : 'done',
  failed: `failed: ${detail}`,
})[state];

export const friendlyError = e => (e?.message === 'Failed to fetch' ? 'Server not reachable.' : e?.message ?? String(e));

/** Starts the gate. `lib` is the library handle ({ client, onChange }), `onReady` runs each time the editor is revealed. */
export function initGate(lib, steps, onReady = () => {}) {
  const { client } = lib;
  const set = stage => { document.body.dataset.stage = stage; };
  let loading = false;

  function drawProgress(states) {
    $('gateProgress').replaceChildren(...steps.map((s, i) => {
      const li = document.createElement('li');
      li.textContent = `${s.label}: ${progressText(states[i].state, states[i].detail)}`;
      if (states[i].state === 'failed') li.className = 'bad';
      return li;
    }));
  }

  async function load() {
    if (loading) return;
    loading = true;
    set('loading');
    $('gateError').hidden = true;
    const states = steps.map(() => ({ state: 'waiting' }));
    drawProgress(states);
    try {
      for (let i = 0; i < steps.length; i++) {
        states[i] = { state: 'loading' };
        drawProgress(states);
        try {
          states[i] = { state: 'done', detail: await steps[i].run() };
        } catch (e) {
          states[i] = { state: 'failed', detail: friendlyError(e) };
          drawProgress(states);
          $('gateError').hidden = false; // Retry / Sign out
          return;
        }
        drawProgress(states);
      }
      set('ready');
      onReady();
    } finally {
      loading = false;
    }
  }

  $('gateRetry').addEventListener('click', load);
  $('gateSignOut').addEventListener('click', () => $('signOut').click());

  // signing in starts the load; signing out (or an expired sign-in) goes back to the form. Library refreshes during a
  // load and after it also call this, hence the stage checks.
  lib.onChange(() => {
    const stage = document.body.dataset.stage;
    if (!client.user) { if (stage !== 'login') set('login'); return; }
    if (stage === 'login' || stage === 'starting') load();
  });

  if (client.user) load(); else set('login');
}
