'use strict';
const kinds = [['Full', 'Everything', "Plex's whole data folder: databases, posters, metadata and settings."], ['Database', 'Databases', 'Your libraries, watch history and playlists. Small and quick.'], ['Playlists', 'Playlists', 'Your playlists, each saved as a file.']];
const days = ['Sunday', 'Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday'];
let tab = 'status', timer, prefs, wasBusy = null;

function twice(a, b, note) { if ($(a).value === $(b).value) return true; say(note, "Those two aren't the same."); return false; }
$('firstForm').onsubmit = e => { e.preventDefault(); if (twice('new1', 'new2', 'firstSaid')) doing(e.submitter, 'firstSaid', async () => { await ask('first', { code: $('code').value, password: $('new1').value }); location.hash = 'settings'; await begin(); }); };
$('enterForm').onsubmit = e => { e.preventDefault(); doing(e.submitter, 'enterSaid', async () => { await ask('enter', { password: $('pass').value }); $('pass').value = ''; await begin(); }); };
$('passForm').onsubmit = e => { e.preventDefault(); if (twice('next1', 'next2', 'passSaid')) doing(e.submitter, 'passSaid', async () => { await ask('password', { old: $('old').value, password: $('next1').value }); $('passForm').reset(); say('passSaid', 'Changed. Everywhere else is signed out.', true); }); };
$('leave').onclick = async () => { await ask('leave', {}); location.reload(); };

for (const b of document.querySelectorAll('nav button')) b.onclick = () => { location.hash = b.dataset.tab; };
onhashchange = () => { if (!$('inside').hidden) show(); };
function show() {
  const want = location.hash.slice(1); tab = ['status', 'backups', 'stereo', 'settings', 'activity'].includes(want) ? want : 'status';
  for (const b of document.querySelectorAll('nav button')) { const on = b.dataset.tab === tab; b.setAttribute('aria-selected', on); b.setAttribute('role', 'tab'); $(b.dataset.tab).hidden = !on; }
  if (tab === 'backups') backups(); if (tab === 'stereo') stereo(); if (tab === 'settings') settings(); if (tab === 'activity') activity();
}

async function status() {
  clearTimeout(timer);
  let s;
  try { s = await ask('status'); } catch (e) { say('jobSaid', e.message); timer = setTimeout(status, 5000); return; }
  $('clock').textContent = s.now; $('zone').textContent = s.zone;
  $('busy').hidden = !s.busy;
  if (s.busy) {
    $('busyWhat').textContent = s.busy; $('stage').textContent = s.cancelling ? 'Cancelling…' : s.stage; $('amounts').textContent = s.amounts;
    if (s.part == null) $('bar').removeAttribute('value'); else $('bar').value = s.part;
    $('cancel').hidden = !s.canCancel; $('cancel').disabled = s.cancelling;
  }
  $('lastBox').hidden = !s.last || !!s.busy;
  if (s.last) { $('lastTitle').textContent = s.last.title; $('lastTitle').className = s.last.good ? 'good' : 'bad'; $('lastText').textContent = `${s.last.text} (${s.last.at})`; }
  $('jobs').replaceChildren(...kinds.map(([k, name, what]) => {
    const j = s.jobs.find(x => x.kind === k);
    return el('section', { className: 'card split' }, el('div', {}, el('h2', { textContent: name }), el('p', { className: 'quiet', textContent: what }),
      el('p', { className: !j.ran ? '' : j.ok ? 'good' : 'bad', textContent: 'Last: ' + j.lastRun + (j.ran && j.message ? ' · ' + j.message : '') }), el('p', { textContent: 'Next: ' + (s.ready ? j.next : 'choose a backup folder in Settings first') })),
      el('button', { textContent: 'Back Up Now', disabled: !!s.busy || !s.ready, onclick: e => doing(e.target, 'jobSaid', async () => { await ask('run/' + k, {}); await status(); }) }));
  }));
  const p = $('plex');
  p.textContent = !s.plex.looked ? 'Looking for Plex…' : s.plex.problem ? s.plex.problem : `Plex's data folder: ${s.plex.folder}` + (s.plex.running ? '' : ". Plex isn't answering at the address in Settings, so playlists can't be backed up now.");
  p.className = s.plex.looked && s.plex.problem ? 'bad' : 'quiet';
  if (wasBusy && !s.busy && tab === 'backups') backups(); if (tab === 'stereo') stereoBusy(!!s.busy, wasBusy && !s.busy);
  wasBusy = s.busy;
  timer = setTimeout(status, s.busy || !s.plex.looked ? 1000 : 8000);
}
$('cancel').onclick = e => doing(e.target, 'jobSaid', async () => { await ask('cancel', {}); await status(); });

async function backups() {
  let b; try { b = await ask('backups'); } catch (e) { say('listSaid', e.message); return; }
  $('space').textContent = b.folder ? `${b.folder}: ${b.free}` : '';
  $('list').replaceChildren(...(b.all.length ? b.all.map(x => el('div', { className: 'item split' },
    el('div', {}, el('b', { textContent: `${kinds.find(k => k[0] === x.kind)[1]}, ${x.when}` }), el('div', { className: x.good ? 'quiet' : 'bad', textContent: [x.size, x.status].filter(Boolean).join(' · ') }), ...x.notes.map(n => el('div', { className: 'quiet', textContent: n }))),
    el('button', { textContent: 'Delete…', onclick: async e => { if (await sure(`Delete this backup? It can't be brought back.\n${x.name}`, 'Delete')) doing(e.target, 'listSaid', async () => { await ask('delete', { name: x.name }); setTimeout(() => { status(); backups(); }, 700); }); } })))
    : [el('p', { className: 'quiet', textContent: 'No backups yet.' })]));
}

function plan(key, name, keep) {
  const p = prefs[key], t = `${String(Math.floor(p.minutes / 60)).padStart(2, '0')}:${String(p.minutes % 60).padStart(2, '0')}`;
  const day = el('select', { id: key + 'Day', ariaLabel: name + ', day' }, ...days.map(d => el('option', { value: d, textContent: d, selected: d === p.day })));
  const time = el('input', { type: 'time', id: key + 'Time', value: t, required: true, ariaLabel: name + ', time' });
  const repeat = el('select', { id: key + 'Repeat', ariaLabel: name + ', how often' }, ...['Off', 'Daily', 'Weekly', 'Monthly'].map(r => el('option', { value: r, textContent: r, selected: r === p.repeat })));
  repeat.onchange = () => { day.disabled = repeat.value === 'Off' || repeat.value === 'Daily'; time.disabled = repeat.value === 'Off'; }; repeat.onchange();
  return el('div', { className: 'plan' }, el('b', { textContent: name }), repeat, day, time, el('label', {}, 'Keep ', el('input', { type: 'number', id: key + 'Keep', min: 1, max: 999, value: keep, required: true })));
}
async function settings() {
  let g; try { g = await ask('settings'); } catch (e) { say('saveSaid', e.message); return; }
  prefs = g.prefs;
  $('folder').value = prefs.folder || g.folders[0] || ''; $('listFolder').value = prefs.playlistFolder;
  $('browse').hidden = $('browseLists').hidden = !g.browse;
  $('shared').replaceChildren(...g.folders.map(f => el('option', { value: f })));
  $('plans').replaceChildren(plan('full', 'Everything', prefs.keepFull), plan('database', 'Databases', prefs.keepDatabase), plan('playlists', 'Playlists', prefs.keepPlaylists));
  $('dated').checked = prefs.includeDated; $('cache').checked = prefs.includeCache; $('logs').checked = prefs.includeLogs;
  $('csv').checked = prefs.playlistCsv; $('m3u').checked = prefs.playlistM3u; $('newLists').checked = prefs.playlistNew;
  $('plexUrl').value = prefs.plexUrl; $('picks').replaceChildren(); say('saveSaid', '');
}
function planOf(key) { const [h, m] = ($(key + 'Time').value || '05:00').split(':').map(Number); return { repeat: $(key + 'Repeat').value, day: $(key + 'Day').value, minutes: h * 60 + m }; }
browser('browse', 'folder'); browser('browseLists', 'listFolder');
$('pick').onclick = e => doing(e.target, 'pickSaid', async () => {
  const all = await ask('playlists');
  if (!all.length) { say('pickSaid', 'Plex has no playlists.'); return; }
  $('picks').replaceChildren(...all.map(l => el('label', { className: 'tick' }, el('input', { type: 'checkbox', checked: prefs.playlistPicks[l.id] ?? $('newLists').checked, 'data-id': l.id }), ' ' + l.title)));
});
$('tryPlex').onclick = e => doing(e.target, 'trySaid', async () => say('trySaid', (await ask('try-plex', { url: $('plexUrl').value })).text, true));
$('prefs').onsubmit = e => {
  e.preventDefault();
  doing($('save'), 'saveSaid', async () => {
    const picks = { ...prefs.playlistPicks }; for (const c of $('picks').querySelectorAll('input')) picks[c.getAttribute('data-id')] = c.checked;
    const all = { folder: $('folder').value, playlistFolder: $('listFolder').value, full: planOf('full'), database: planOf('database'), playlists: planOf('playlists'), keepFull: +$('fullKeep').value, keepDatabase: +$('databaseKeep').value, keepPlaylists: +$('playlistsKeep').value,
      includeDated: $('dated').checked, includeCache: $('cache').checked, includeLogs: $('logs').checked, playlistCsv: $('csv').checked, playlistM3u: $('m3u').checked, playlistNew: $('newLists').checked, playlistPicks: picks, plexUrl: $('plexUrl').value };
    try { await ask('settings', all); }
    catch (x) { if (!x.anyway || !await sure(x.message, 'Use It Anyway')) throw x; await ask('settings', { ...all, anyway: true }); }
    prefs = { ...prefs, ...all }; say('saveSaid', 'Saved.', true); status();
  });
};
async function activity() { try { const l = $('log'); l.textContent = (await ask('log')).text; l.scrollTop = l.scrollHeight; } catch (e) { $('log').textContent = e.message; } }
$('refresh').onclick = activity;

async function begin() {
  const d = await ask('door');
  $('first').hidden = d.chosen; $('enter').hidden = !d.chosen || d.inside; $('inside').hidden = $('leave').hidden = !d.inside;
  if (d.inside) { show(); await status(); }
}
begin().catch(e => { document.querySelector('main').prepend(el('p', { className: 'bad', textContent: e.message })); });
