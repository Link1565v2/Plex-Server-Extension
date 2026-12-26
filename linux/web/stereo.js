'use strict';
let sound, folders = [], stLoaded = false;
const clock = m => `${String(Math.floor(m / 60)).padStart(2, '0')}:${String(m % 60).padStart(2, '0')}`;
const minutes = id => { const [h, m] = $(id).value.split(':').map(Number); return h * 60 + m; };

function sayLanguage() {
  const l = sound.languages.find(x => x.code === $('stLang').value);
  $('stFirstLangText').textContent = `Always play ${l.said} first, in files that have it`;
  $('stHow').textContent = `${l.said} goes first and gets a clear stereo track if it's only there in surround. Other languages all stay. The second tick is only for accounts or players that don't pick ${l.plain} by themselves: it copies a lot of files just to change their order.`;
  $('stSubs').textContent = `Subtitles are marked to match: with ${l.plain} sound, only those for signs and foreign parts come on; with no ${l.plain} sound, the full ${l.plain} ones.`;
  $('stKinds').textContent = l.kinds; $('stKinds').hidden = !l.kinds;
}
$('stLang').onchange = sayLanguage;
$('stFirstLang').onchange = () => { $('stReorder').disabled = !$('stFirstLang').checked; };

function sayFolders() {
  $('stMedia').replaceChildren(...(folders.length ? folders.map(f => el('div', { className: 'item split' }, el('div', {}, el('b', { textContent: f.path }), f.problem ? el('div', { className: 'bad', textContent: f.problem }) : null),
    sound.container ? null : el('button', { type: 'button', textContent: 'Remove', onclick: () => { folders = folders.filter(x => x !== f); sayFolders(); } })))
    : [el('p', { className: 'quiet', textContent: 'None yet, so no films can be changed.' })]));
}
browser('stBrowse', 'stFolder', () => { const path = $('stFolder').value; if (path && !folders.some(f => f.path === path)) folders = [...folders, { path }]; sayFolders(); });

/** What's happening, without touching anything that's being filled in. */
function sayState(s) {
  $('stState').textContent = s.state; $('stNext').textContent = s.next; $('stBarred').textContent = s.barred || ''; $('stTools').textContent = s.noTools || ''; $('stKept').textContent = s.kept;
  say('stSaid', s.said, s.well);
  const had = $('stOne').value; $('stOneBox').hidden = !s.found?.length;
  $('stOne').replaceChildren(...(s.found || []).map(f => el('option', { value: f.file, textContent: f.title }))); if ((s.found || []).some(f => f.file === had)) $('stOne').value = had;
}
async function stereo(afresh) {
  let s; try { s = await ask('stereo'); } catch (e) { say('stSaid', e.message); return; }
  sayState(s); doneList();
  if (stLoaded && !afresh) return;
  stLoaded = true; sound = s; const n = s.sound;
  $('stOn').checked = n.on; $('stFrom').value = clock(n.from); $('stTo').value = clock(n.to); $('stAtOnce').value = n.atOnce; $('stKeep').value = n.keepDays; $('stConvert').checked = n.convert; $('stFirst').checked = n.first;
  $('stLevel').value = [...$('stLevel').options].map(o => o.value).sort((a, b) => Math.abs(a - n.level) - Math.abs(b - n.level))[0];
  $('stLang').replaceChildren(...s.languages.map(l => el('option', { value: l.code, textContent: l.name }))); $('stLang').value = n.language;
  $('stSystem').textContent = s.system; $('stEarlier').textContent = s.earlier; $('stEarlierBox').hidden = !s.earlier;
  $('stFirstLang').checked = n.languageFirst; $('stReorder').checked = n.reorder; $('stReorder').disabled = !n.languageFirst; sayLanguage();
  folders = s.media; $('stAdd').hidden = s.container; sayFolders(); say('stSaveSaid', '');
  await libraries();
}
async function libraries() {
  const picked = new Set(sound.sound.only);
  try {
    const all = await ask('stereo/libraries'); say('stLibsSaid', '');
    $('stLibs').replaceChildren(...(all.length ? all.map(l => el('label', { className: 'tick' }, el('input', { type: 'checkbox', value: l.id, checked: picked.has(l.id) }), ' ' + l.title)) : [el('p', { className: 'quiet', textContent: 'Plex has no film or TV libraries.' })]));
  } catch (e) { $('stLibs').replaceChildren(); say('stLibsSaid', e.message); }
}
async function doneList() {
  try {
    const all = await ask('stereo/done');
    $('stDone').replaceChildren(...all.map(d => el('div', { className: 'item split' }, el('div', {}, el('b', { textContent: d.title, title: d.file }), el('div', { className: d.good ? 'quiet' : 'bad', textContent: `${d.when} · ${d.how}` })),
      d.back ? el('button', { textContent: 'Put Original Back…', onclick: async e => { if (await sure(`Put the original of ${d.title} back, and take away the one with the new track?`, 'Put It Back')) doing(e.target, 'stDoneSaid', async () => { await ask('stereo/back', { file: d.file }); await status(); }); } }) : null)));
  } catch (e) { say('stDoneSaid', e.message); }
}
function stereoBusy(busy, ended) {
  for (const id of ['stCheck', 'stGo', 'stTry']) $(id).disabled = busy;
  if (ended) stereo();
}

/** Saves what's on the tab. False when a question was answered with Cancel. */
async function saveSound() {
  const shown = [...$('stLibs').querySelectorAll('input')];
  // (libraries that couldn't be shown now keep what was chosen for them)
  const only = shown.length ? shown.filter(c => c.checked).map(c => c.value) : sound.sound.only;
  const n = { on: $('stOn').checked, from: minutes('stFrom'), to: minutes('stTo'), level: +$('stLevel').value, first: $('stFirst').checked, convert: $('stConvert').checked, atOnce: +$('stAtOnce').value, language: $('stLang').value,
    languageFirst: $('stFirstLang').checked, reorder: $('stReorder').checked, keepDays: +$('stKeep').value, only, media: folders.map(f => f.path), tools: sound.sound.tools };
  const kept = n.keepDays ? `Each original is kept for ${n.keepDays} day${n.keepDays === 1 ? '' : 's'}, then deleted for good.` : "The originals won't be kept.";
  if (n.on && !sound.sound.on && !await sure(`Every night, films and episodes in the ticked libraries that need it will be replaced by a copy with the new stereo track.\n\n${kept}\n\nIf you haven't yet, try one first (Check Library, then Try This One…), and listen to it in Plex. Turn this on?`, 'Turn It On')) return false;
  try { await ask('stereo', n); }
  catch (x) {
    if (!x.those) throw x;
    const which = await choose(x.message, 'Only New Ones', 'Those Here Too'); if (which < 0) return false;
    await ask('stereo', { ...n, those: which ? 'all' : 'new' });
  }
  await stereo(true); return true;
}
$('stForm').onsubmit = e => { e.preventDefault(); doing($('stSave'), 'stSaveSaid', async () => { if (await saveSound()) say('stSaveSaid', 'Saved.', true); }); };
$('stUndo').onclick = e => doing(e.target, 'stSaveSaid', () => stereo(true));
const first = work => async () => { if (!$('stForm').reportValidity() || !await saveSound()) return; await work(); await status(); };
$('stCheck').onclick = e => doing(e.target, 'stSaid', first(() => ask('stereo/check', {})));
$('stGo').onclick = e => doing(e.target, 'stSaid', first(async () => {
  const k = +$('stKeep').value;
  if (await sure(`Start on everything in the ticked libraries that needs a stereo track?\n\nIt goes on until it's finished or you press Cancel on the Status tab, and carries on where it left off next time. ${k ? `Each original is kept for ${k} day${k === 1 ? '' : 's'}, then deleted for good.` : "The originals won't be kept."}`, 'Start')) await ask('stereo/start', {});
}));
$('stTry').onclick = async e => { const o = $('stOne').selectedOptions[0]; if (o && await sure(`Give ${o.textContent} its stereo track now? Its original is kept, and can be put back.`, 'Try It')) doing(e.target, 'stSaid', async () => { await ask('stereo/one', { file: o.value }); await status(); }); };
$('stRedo').onclick = async e => { const l = sound.languages.find(x => x.code === sound.sound.language); if (await sure(`Look at the films that were already here again, for ${l.said}? Those with ${l.plain} sound may be copied again to have it first and in clear stereo. That can take many nights for a big library.`, 'Do Those Too')) doing(e.target, 'stSaveSaid', async () => { await ask('stereo/redo', {}); await stereo(true); }); };
$('stRetry').onclick = e => doing(e.target, 'stDoneSaid', async () => say('stDoneSaid', (await ask('stereo/retry', {})).text, true));
