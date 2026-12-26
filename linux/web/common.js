'use strict';
// Everything shown is put in as text, never as HTML: names come from Plex and from folders.
const $ = id => document.getElementById(id);
function el(tag, props, ...inside) {
  const e = document.createElement(tag);
  for (const [k, v] of Object.entries(props || {})) if (k in e) e[k] = v; else e.setAttribute(k, v);
  e.append(...inside.filter(x => x != null));
  return e;
}
async function ask(path, body) {
  let r;
  try {
    r = await fetch('/api/' + path, body === undefined ? {} : { method: 'POST', headers: { 'Content-Type': 'application/json', 'X-StormKeeper': '1' }, body: JSON.stringify(body) });
  } catch { throw new Error("StormKeeper isn't answering."); }
  const text = await r.text();
  let got = {};
  try { got = text ? JSON.parse(text) : {}; } catch { }
  if (r.status === 401) { location.reload(); throw new Error('Signed out.'); }
  if (!r.ok) throw Object.assign(new Error(got.error || `Something went wrong (${r.status}).`), got);
  return got;
}
function say(id, text, good) { const e = $(id); e.textContent = text || ''; e.className = 'said ' + (good ? 'good' : 'bad'); }
/** Runs something a button asked for: the button waits, and what goes wrong is said beside it. */
async function doing(button, note, work) {
  button.disabled = true; if (note) say(note, '');
  try { return await work(); } catch (e) { if (note) say(note, e.message); else alert(e.message); }
  finally { button.disabled = false; }
}
const sure = async (text, yes) => await choose(text, yes) === 0;
/** Which answer was chosen, from 0; or -1 for Cancel. */
function choose(text, ...answers) {
  return new Promise(done => {
    const d = el('dialog', {}, el('p', { textContent: text }));
    const end = v => { d.close(); d.remove(); done(v); };
    d.append(el('div', { className: 'row' }, ...answers.map((a, i) => el('button', { textContent: a, className: i ? '' : 'main', onclick: () => end(i) })), el('button', { textContent: 'Cancel', onclick: () => end(-1) })));
    d.oncancel = () => end(-1);
    document.body.append(d); d.showModal();
  });
}
/** Looking through the server's folders to fill a box, under the button that asks for it. */
function browser(button, box, chosen) {
  const where = el('b'), free = el('span', { className: 'quiet' }), inside = el('div', { className: 'folders' }), said = el('p', { className: 'said', id: button + 'Said' });
  const use = el('button', { type: 'button', textContent: 'Use This Folder', onclick: () => { $(box).value = where.textContent; panel.hidden = true; if (chosen) chosen(); } });
  const panel = el('div', { hidden: true }, el('p', {}, where, ' ', free), inside, el('div', { className: 'row' }, use, el('button', { type: 'button', textContent: 'Cancel', onclick: () => { panel.hidden = true; } })));
  $(button).after(panel, said);
  const go = (name, to) => el('button', { type: 'button', textContent: name, onclick: e => doing(e.target, said.id, () => open(to)) });
  async function open(path) {
    const f = await ask('folders', { path }), at = f.path; panel.hidden = false; where.textContent = at; free.textContent = f.free; say(said.id, '');
    inside.replaceChildren(...(at === '/' ? [] : [go('↑ Up', at.replace(/\/[^/]*$/, '') || '/')]), ...f.inside.map(n => go(n, (at === '/' ? '' : at) + '/' + n)));
  }
  $(button).onclick = e => doing(e.target, said.id, () => open($(box).value.startsWith('/') ? $(box).value : '/').catch(() => open('/')));
}
