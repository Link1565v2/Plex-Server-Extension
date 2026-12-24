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
function sure(text, yes) {
  return new Promise(done => {
    const d = el('dialog', {}, el('p', { textContent: text }));
    const end = v => { d.close(); d.remove(); done(v); };
    d.append(el('div', { className: 'row' }, el('button', { textContent: yes, className: 'main', onclick: () => end(true) }), el('button', { textContent: 'Cancel', onclick: () => end(false) })));
    d.oncancel = () => end(false);
    document.body.append(d); d.showModal();
  });
}
