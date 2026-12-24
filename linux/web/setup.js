'use strict';
let at = '/', plexes = [];
$('codeForm').onsubmit = e => { e.preventDefault(); doing(e.submitter, 'codeSaid', async () => { await ask('first', { code: $('code').value }); await begin(); }); };
const plan = () => ({ plex: document.querySelector('input[name=plex]:checked')?.value || '', backups: $('backups').value.trim(), port: +$('port').value, plexUrl: $('plexUrl').value.trim().replace(/\/+$/, ''), zone: $('zone').value.trim() });
function changed() { $('make').hidden = true; $('report').replaceChildren(); $('composeBox').hidden = true; }
$('steps').oninput = changed;

async function look() {
  const f = await ask('plex'); plexes = f.all;
  $('found').replaceChildren(...f.all.map((p, i) => el('label', { className: 'choice' }, el('input', { type: 'radio', name: 'plex', value: p.name, checked: i === 0, onchange: () => { $('plexUrl').value = p.url; } }), ` ${p.name} (${p.image})${p.running ? '' : ', stopped'}`,
    ...p.folders.map(x => el('small', { className: 'quiet', textContent: x })),
    p.unnamed ? el('small', { className: 'bad', textContent: "Plex's library is in a volume without a name. When Plex's container is made again (to update it, say), Plex starts with a new one, and StormKeeper has to be set up again to see it." }) : null)));
  say('foundSaid', f.all.length ? '' : "No Plex container was found. Is Plex running in Docker on this machine?");
  if (f.all.length) $('plexUrl').value = f.all[0].url;
  $('browse').hidden = !f.browse; if (!$('zone').value) $('zone').value = f.zone || Intl.DateTimeFormat().resolvedOptions().timeZone || 'UTC';
  $('make').textContent = f.again ? 'Set StormKeeper Up Again' : 'Set Up StormKeeper';
}
$('again').onclick = e => doing(e.target, 'foundSaid', async () => { changed(); await look(); });

async function open(path) {
  const f = await ask('folders', { path }); at = f.path; $('browser').hidden = false; $('at').textContent = at; $('free').textContent = f.free; say('browseSaid', '');
  const go = (name, to) => el('button', { type: 'button', textContent: name, onclick: e => doing(e.target, 'browseSaid', () => open(to)) });
  $('inside').replaceChildren(...(at === '/' ? [] : [go('↑ Up', at.replace(/\/[^/]*$/, '') || '/')]), ...f.inside.map(n => go(n, (at === '/' ? '' : at) + '/' + n)));
}
$('browse').onclick = e => doing(e.target, 'browseSaid', () => open($('backups').value.startsWith('/') ? $('backups').value : '/').catch(() => open('/')));
$('use').onclick = () => { $('backups').value = at; $('browser').hidden = true; changed(); };

$('steps').onsubmit = e => {
  e.preventDefault(); changed();
  doing($('check'), 'checkSaid', async () => {
    const r = await ask('try', plan());
    const line = (good, bad) => el('p', { className: bad ? 'bad' : 'good', textContent: bad ? '✗ ' + bad : '✓ ' + good });
    $('report').replaceChildren(line(`Plex's library can be read (${r.folder})`, r.plex), line('Backups can be written' + (r.free ? ` (${r.free} free)` : ''), r.backups), line('Plex answers', r.address && r.address + ' Only playlist backups need this, and it can be changed later.'));
    $('make').hidden = !!(r.plex || r.backups);
  });
};
$('compose').onclick = e => { if ($('steps').reportValidity()) doing(e.target, 'checkSaid', async () => { $('composeText').textContent = (await ask('compose', plan())).text; $('composeBox').hidden = false; }); };
$('make').onclick = e => doing(e.target, 'makeSaid', async () => {
  const r = await ask('make', plan());
  $('steps').hidden = true; $('done').hidden = false; $('open').href = `http://${location.hostname}:${r.port}/`; $('open').textContent = $('open').href;
  if (r.code) $('itsCode').textContent = r.code; else $('codeLine').textContent = 'Your password is the one you had.';
});
$('close').onclick = $('close2').onclick = async () => { try { await ask('close', {}); } catch { } for (const id of ['steps', 'done', 'close']) $(id).hidden = true; $('closed').hidden = false; };

async function begin() {
  const d = await ask('door'); $('codeBox').hidden = d.inside; $('steps').hidden = $('close').hidden = !d.inside;
  if (d.inside) { try { $('zones').replaceChildren(...Intl.supportedValuesOf('timeZone').map(z => el('option', { value: z }))); } catch { } await look(); }
}
begin().catch(e => { document.querySelector('main').prepend(el('p', { className: 'bad', textContent: e.message })); });
