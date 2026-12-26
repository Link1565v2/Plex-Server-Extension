'use strict';
$('codeForm').onsubmit = e => { e.preventDefault(); doing(e.submitter, 'codeSaid', async () => { await ask('first', { code: $('code').value }); await begin(); }); };
const plan = () => ({ plex: document.querySelector('input[name=plex]:checked')?.value || '', backups: $('backups').value.trim(), port: +$('port').value, plexUrl: $('plexUrl').value.trim().replace(/\/+$/, ''), zone: $('zone').value.trim(), language: $('language').value,
  media: [...$('media').querySelectorAll('input:checked')].map(c => c.value) });
function changed() { $('make').hidden = true; $('report').replaceChildren(); $('composeBox').hidden = true; }
$('steps').oninput = changed;

let had = null;
function shelves(p) {
  $('media').replaceChildren(...(p && p.media.length ? p.media.map(m => el('label', { className: 'tick' }, el('input', { type: 'checkbox', value: m.at, checked: !!had?.media.includes(m.at) }), ` ${m.at}`, el('span', { className: 'quiet', textContent: ` (${m.from})${m.readOnly ? '. Plex itself can only read this one' : ''}` })))
    : [el('p', { className: 'quiet', textContent: 'Plex has no folders of films here.' })]));
}
function languages(f) {
  if ($('language').options.length) return;
  $('language').replaceChildren(...f.languages.map(l => el('option', { value: l.code, textContent: l.name })));
  // (what the browser's in is a good guess when the server doesn't say)
  const b = navigator.language.toLowerCase(), mine = f.languages.find(l => l.code.toLowerCase() === b) || f.languages.find(l => l.code === b.split('-')[0]);
  $('language').value = had?.language || f.language || mine?.code || 'en';
  $('languageFrom').textContent = had?.language ? 'As it was set up before. Once Stereo Sound has been saved, it\'s changed on its own tab.' : f.language ? "That's what this server is set to." : mine ? "This server's language couldn't be told, so this is your browser's." : "This server's language couldn't be told, so it's English. Choose yours.";
}

async function look() {
  const f = await ask('plex'); had = f.had; languages(f); shelves(f.all[0]);
  $('found').replaceChildren(...f.all.map((p, i) => el('label', { className: 'choice' }, el('input', { type: 'radio', name: 'plex', value: p.name, checked: i === 0, onchange: () => { $('plexUrl').value = p.url; shelves(p); } }), ` ${p.name} (${p.image})${p.running ? '' : ', stopped'}`,
    ...p.folders.map(x => el('small', { className: 'quiet', textContent: x })),
    p.unnamed ? el('small', { className: 'bad', textContent: "Plex's library is in a volume without a name. When Plex's container is made again (to update it, say), Plex starts with a new one, and StormKeeper has to be set up again to see it." }) : null)));
  say('foundSaid', f.all.length ? '' : f.installed ? "Plex is installed on this machine, not in Docker. Close this setup and install StormKeeper itself instead: the link above has it." : "No Plex container was found. Is Plex running in Docker on this machine? If it's installed instead, use the link above.");
  if (f.windows) { $('backups').placeholder = 'D:\\Backups\\Plex'; $('windowsFolder').hidden = false; }
  if (f.all.length) $('plexUrl').value = f.all[0].url;
  $('browse').hidden = !f.browse; if (!$('zone').value) $('zone').value = f.zone || Intl.DateTimeFormat().resolvedOptions().timeZone || 'UTC';
  $('make').textContent = f.again ? 'Set StormKeeper Up Again' : 'Set Up StormKeeper';
}
$('again').onclick = e => doing(e.target, 'foundSaid', async () => { changed(); await look(); });

browser('browse', 'backups', changed);

$('steps').onsubmit = e => {
  e.preventDefault(); changed();
  doing($('check'), 'checkSaid', async () => {
    const r = await ask('try', plan());
    const line = (good, bad) => el('p', { className: bad ? 'bad' : 'good', textContent: bad ? '✗ ' + bad : '✓ ' + good });
    $('report').replaceChildren(line(`Plex's library can be read (${r.folder})`, r.plex), line('Backups can be written' + (r.free ? ` (${r.free} free)` : ''), r.backups), ...(plan().media.length ? [line('Stereo Sound can change the films in the folders you ticked', r.media)] : []), line('Plex answers', r.address && r.address + ' Only playlist backups need this, and it can be changed later.'));
    $('make').hidden = !!(r.plex || r.backups || r.media);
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
