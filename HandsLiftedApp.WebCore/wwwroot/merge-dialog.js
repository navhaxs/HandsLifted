// The "someone saved this while you were editing" dialog: one Mine / Theirs choice for each part both of you changed.
// Markup is #mergeDialog in index.html. Resolves {partKey: 'mine'|'theirs'}, or null when cancelled.
import { choicesFrom } from './merge-flow.js';

const shorten = text => (text.length > 240 ? text.slice(0, 240) + '...' : text);

export function askParts(what, conflicts) {
  const dialog = document.getElementById('mergeDialog');
  document.getElementById('mergeTitle').textContent = `${what} was saved by someone else while you were editing`;
  const box = document.getElementById('mergeParts');
  box.replaceChildren(...conflicts.map(c => {
    const set = document.createElement('fieldset');
    const legend = document.createElement('legend');
    legend.textContent = c.label;
    set.append(legend);
    for (const [side, who, text] of [['mine', 'Yours', c.mine], ['theirs', 'Theirs', c.theirs]]) {
      const label = document.createElement('label');
      label.className = 'check';
      const radio = document.createElement('input');
      Object.assign(radio, { type: 'radio', name: c.key, value: side, checked: side === 'mine' });
      const span = document.createElement('span');
      span.textContent = `${who}: ${shorten(text)}`;
      label.append(radio, span);
      set.append(label);
    }
    return set;
  }));

  return new Promise(resolve => {
    dialog.addEventListener('close', () => {
      if (dialog.returnValue !== 'ok') return resolve(null);
      resolve(choicesFrom(conflicts, key => [...dialog.querySelectorAll('input[type=radio]')].find(r => r.name === key && r.checked)?.value));
    }, { once: true });
    dialog.returnValue = '';
    dialog.showModal();
  });
}
