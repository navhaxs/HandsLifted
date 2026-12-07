// Runs the real PocketBase binary with this folder's migrations and hooks against a throw-away data dir on a random port, and
// exercises /api/portal/pull and /api/portal/push with the Portal contract's sample records.
// Run: tools\server.ps1 test   (needs tools\server.ps1 install first)
import { test, before, after } from 'node:test';
import assert from 'node:assert/strict';
import { spawn, execFileSync } from 'node:child_process';
import { createHash, randomUUID } from 'node:crypto';
import { mkdtempSync, readFileSync, rmSync, existsSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';
import net from 'node:net';
import { fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const server = path.join(here, '..');
const samples = path.join(server, '..', 'HandsLiftedApp.Portal.Tests', 'Samples');
const exe = process.env.POCKETBASE_EXE ?? path.join(server, 'bin', 'pocketbase', 'pocketbase.exe');
const sample = name => JSON.parse(readFileSync(path.join(samples, name), 'utf8'));

let proc, dir, base;
const tokens = {};

const freePort = () => new Promise(resolve => {
  const s = net.createServer().listen(0, '127.0.0.1', () => { const { port } = s.address(); s.close(() => resolve(port)); });
});

async function api(pathAndQuery, { method = 'GET', body, token } = {}) {
  const res = await fetch(base + pathAndQuery, {
    method,
    headers: { 'Content-Type': 'application/json', ...(token ? { Authorization: token } : {}) },
    body: body ? JSON.stringify(body) : undefined,
  });
  const text = await res.text();
  return { status: res.status, json: text ? JSON.parse(text) : null };
}

const push = (token, ...records) => api('/api/portal/push', { method: 'POST', token, body: { records, schemaVersion: 1 } });
const envelope = (collection, record, version = 0, deleted = false) =>
  ({ collection, meta: { id: record.meta.id, version, updatedAt: record.meta.updatedAt, deleted }, data: record });

before(async () => {
  assert.ok(existsSync(exe), `PocketBase not found at ${exe}: run tools\\server.ps1 install`);
  dir = mkdtempSync(path.join(tmpdir(), 'portal-pb-'));
  const common = [`--dir=${dir}`, `--hooksDir=${path.join(server, 'pb_hooks')}`, `--migrationsDir=${path.join(server, 'pb_migrations')}`];
  execFileSync(exe, ['superuser', 'upsert', 'root@example.test', 'test-password-123', ...common]);
  const port = await freePort();
  base = `http://127.0.0.1:${port}`;
  let log = '';
  proc = spawn(exe, ['serve', ...common, `--http=127.0.0.1:${port}`], { stdio: ['ignore', 'pipe', 'pipe'], env: { ...process.env, PORTAL_MEDIA_MAX_MB: '1' } });
  proc.stdout.on('data', d => { log += d; });
  proc.stderr.on('data', d => { log += d; });
  for (let i = 0; i < 100; i++) {
    try { if ((await fetch(base + '/api/health')).ok) break; } catch { /* not up yet */ }
    await new Promise(r => setTimeout(r, 100));
    if (i === 99) throw new Error('PocketBase did not start:\n' + log);
  }

  const su = await api('/api/collections/_superusers/auth-with-password', { method: 'POST', body: { identity: 'root@example.test', password: 'test-password-123' } });
  for (const role of ['admin', 'editor', 'contributor']) {
    const email = `${role}@example.test`;
    const created = await api('/api/collections/users/records', {
      method: 'POST', token: su.json.token,
      body: { email, password: 'test-password-123', passwordConfirm: 'test-password-123', role, verified: true },
    });
    assert.equal(created.status, 200, JSON.stringify(created.json));
    tokens[role] = (await api('/api/collections/users/auth-with-password', { method: 'POST', body: { identity: email, password: 'test-password-123' } })).json.token;
  }
});

after(() => { proc?.kill(); if (dir) { try { rmSync(dir, { recursive: true, force: true }); } catch { /* the process may still hold the db */ } } });

test('endpoints need a signed-in user', async () => {
  assert.equal((await api('/api/portal/pull')).status, 401);
  assert.equal((await push(undefined, envelope('songs', sample('song.json')))).status, 401);
});

test('clients cannot read or write the collections directly (only through the portal endpoints)', async () => {
  const list = await api('/api/collections/songs/records', { token: tokens.admin });
  assert.ok(list.status === 403 || list.status === 404, `status ${list.status}`);
  const create = await api('/api/collections/songs/records', { method: 'POST', token: tokens.admin, body: { uuid: 'x' } });
  assert.ok(create.status === 403 || create.status === 404, `status ${create.status}`);
});

test('a contributor cannot change songs but can change plans', async () => {
  const song = await push(tokens.contributor, envelope('songs', sample('song.json')));
  assert.equal(song.json.results[0].outcome, 'Rejected');
  assert.match(song.json.results[0].message, /role/);

  const plan = await push(tokens.contributor, envelope('plans', sample('plan.json')));
  assert.deepEqual(plan.json.results[0], { id: sample('plan.json').meta.id, outcome: 'Accepted', newVersion: 1 });
});

test('song and theme: create, read back, stale push rejected with the server copy, update, soft delete', async () => {
  const theme = sample('theme.json');
  const song = sample('song.json');

  const created = await push(tokens.editor, envelope('themes', theme), envelope('songs', song));
  assert.deepEqual(created.json.results.map(r => [r.outcome, r.newVersion]), [['Accepted', 1], ['Accepted', 1]]);
  assert.equal(created.json.schemaVersion, 1);

  const pulled = await api('/api/portal/pull?collections=songs,themes', { token: tokens.contributor });
  assert.equal(pulled.status, 200);
  assert.ok(pulled.json.serverTime);
  const stored = pulled.json.records.find(r => r.collection === 'songs');
  assert.equal(stored.meta.id, song.meta.id);
  assert.equal(stored.meta.version, 1);
  assert.equal(stored.data.title, 'Amazing Grace');
  assert.equal(stored.data.meta.version, 1, 'server rewrites meta inside data');
  assert.deepEqual(stored.data.arrangements, song.arrangements);
  assert.equal(pulled.json.records.find(r => r.collection === 'themes').data.fontFamily, 'Playfair Display');

  // someone else saved first: version 0 again is now stale
  const stale = await push(tokens.admin, envelope('songs', { ...song, title: 'Stale edit' }));
  const rejected = stale.json.results[0];
  assert.equal(rejected.outcome, 'Rejected');
  assert.equal(rejected.serverCopy.meta.version, 1);
  assert.equal(rejected.serverCopy.data.title, 'Amazing Grace');

  const updated = await push(tokens.editor, envelope('songs', { ...song, title: 'Amazing Grace (2)' }, 1));
  assert.deepEqual(updated.json.results[0].newVersion, 2);

  const deleted = await push(tokens.editor, envelope('songs', song, 2, true));
  assert.equal(deleted.json.results[0].newVersion, 3);
  const after = (await api('/api/portal/pull?collections=songs', { token: tokens.editor })).json.records[0];
  assert.equal(after.meta.deleted, true);
  assert.equal(after.meta.version, 3);
});

test('pull since returns only newer records', async () => {
  const before = (await api('/api/portal/pull?collections=themes', { token: tokens.editor })).json;
  assert.equal(before.records.length, 1);
  await new Promise(r => setTimeout(r, 20));
  const none = await api('/api/portal/pull?collections=themes&since=' + encodeURIComponent(new Date(Date.now() + 1000).toISOString()), { token: tokens.editor });
  assert.equal(none.json.records.length, 0);
  const all = await api('/api/portal/pull?collections=themes&since=' + encodeURIComponent('2020-01-01T00:00:00Z'), { token: tokens.editor });
  assert.equal(all.json.records.length, 1);
  assert.equal((await api('/api/portal/pull?since=not-a-date', { token: tokens.editor })).status, 400);
});

test('bad records are rejected individually and do not stop the rest', async () => {
  const font = sample('font.json');
  const result = await push(tokens.admin,
    { collection: 'nope', meta: { id: font.meta.id, version: 0 }, data: {} },
    { collection: 'fonts', meta: { id: 'not-a-uuid', version: 0 }, data: {} },
    { collection: 'fonts', meta: { id: font.meta.id, version: 7 }, data: font },
    envelope('fonts', font));
  assert.deepEqual(result.json.results.map(r => r.outcome), ['Rejected', 'Rejected', 'Rejected', 'Accepted']);
  assert.match(result.json.results[0].message, /Unknown collection/);
  assert.match(result.json.results[1].message, /UUID/);
  assert.match(result.json.results[2].message, /version 0/);
});

// ---- media files ----------------------------------------------------------------------------------------------------------

const md5 = bytes => createHash('md5').update(bytes).digest('hex');
const png = n => Buffer.concat([Buffer.from([0x89, 0x50, 0x4e, 0x47]), Buffer.alloc(n, 7)]); // fake bytes: the type is decided by the extension

async function upload(token, { id = randomUUID(), name = 'bg.png', bytes = png(1000), hash = md5(bytes), field = 'file' } = {}) {
  const form = new FormData();
  if (id !== null) form.set('id', id);
  form.set('name', name);
  if (hash !== null) form.set('md5', hash);
  form.set(field, new Blob([bytes]), name);
  const res = await fetch(base + '/api/portal/media', { method: 'POST', headers: token ? { Authorization: token } : {}, body: form });
  const text = await res.text();
  return { status: res.status, json: text ? JSON.parse(text) : null, id, bytes };
}
const raw = (pathAndQuery, token, headers = {}) => fetch(base + pathAndQuery, { headers: { ...(token ? { Authorization: token } : {}), ...headers } });

test('media: upload needs an editor or admin; any signed-in role may read', async () => {
  assert.equal((await upload(undefined)).status, 401);
  const denied = await upload(tokens.contributor);
  assert.equal(denied.status, 403);
  assert.equal((await api('/api/portal/media')).status, 401);
  assert.equal((await raw('/api/portal/media/' + randomUUID())).status, 401);

  const up = await upload(tokens.editor);
  assert.equal(up.status, 201, JSON.stringify(up.json));
  assert.equal(up.json.id, up.id);
  assert.equal(up.json.mime, 'image/png');
  assert.equal(up.json.size, up.bytes.length);
  assert.equal(up.json.md5, md5(up.bytes));
  assert.equal(up.json.deleted, false);

  const got = await raw('/api/portal/media/' + up.id, tokens.contributor);
  assert.equal(got.status, 200);
  assert.deepEqual(Buffer.from(await got.arrayBuffer()), up.bytes);
  assert.equal(got.headers.get('content-type'), 'image/png');
  assert.equal(got.headers.get('x-content-type-options'), 'nosniff');
  assert.equal(got.headers.get('etag'), `"${md5(up.bytes)}"`);
  assert.match(got.headers.get('content-disposition'), /^attachment/);
});

test('media: Range requests work (video seeking)', async () => {
  const bytes = Buffer.from(Array.from({ length: 5000 }, (_, i) => i % 251));
  const up = await upload(tokens.admin, { name: 'loop.mp4', bytes });
  assert.equal(up.status, 201, JSON.stringify(up.json));
  const part = await raw('/api/portal/media/' + up.id, tokens.admin, { Range: 'bytes=100-199' });
  assert.equal(part.status, 206, await part.clone().text());
  assert.deepEqual(Buffer.from(await part.arrayBuffer()), bytes.subarray(100, 200));
});

test('media: uploading the same id and md5 again is a no-op; different content under that id is refused', async () => {
  const first = await upload(tokens.editor);
  assert.equal(first.status, 201);
  const again = await upload(tokens.editor, { id: first.id, bytes: first.bytes });
  assert.equal(again.status, 200);
  assert.deepEqual(again.json, first.json);
  const other = await upload(tokens.editor, { id: first.id, bytes: png(2000) });
  assert.equal(other.status, 409);
  const still = await raw('/api/portal/media/' + first.id, tokens.editor);
  assert.deepEqual(Buffer.from(await still.arrayBuffer()), first.bytes);
});

test('media: bad uploads are refused', async () => {
  assert.equal((await upload(tokens.editor, { id: 'not-a-uuid' })).status, 400);
  assert.equal((await upload(tokens.editor, { id: null })).status, 400);
  assert.equal((await upload(tokens.editor, { hash: 'abc' })).status, 400);
  assert.equal((await upload(tokens.editor, { hash: null })).status, 400);
  const exe = await upload(tokens.editor, { name: 'evil.exe' });
  assert.equal(exe.status, 400);
  assert.match(exe.json.message, /not accepted/);
  assert.equal((await upload(tokens.editor, { name: 'page.html' })).status, 400);
  assert.equal((await upload(tokens.editor, { name: 'noextension' })).status, 400);
  assert.equal((await upload(tokens.editor, { bytes: Buffer.alloc(0), hash: md5(Buffer.alloc(0)) })).status, 400);
  assert.equal((await upload(tokens.editor, { field: 'other' })).status, 400);
});

test('media: the size limit (PORTAL_MEDIA_MAX_MB, 1 here) is enforced', async () => {
  const r = await upload(tokens.editor, { bytes: png(1024 * 1024 + 10) });
  assert.equal(r.status, 400);
  assert.match(r.json.message, /larger than 1 MB/);
});

test('media: a folder part in the name is dropped', async () => {
  const r = await upload(tokens.editor, { name: '..\\..\\etc/pic.JPG' });
  assert.equal(r.status, 201, JSON.stringify(r.json));
  assert.equal(r.json.name, 'pic.JPG');
  assert.equal(r.json.mime, 'image/jpeg');
});

test('media: list since, and a soft delete hides the file but keeps the item', async () => {
  const before = await api('/api/portal/media', { token: tokens.contributor });
  assert.equal(before.status, 200);
  const stamp = before.json.serverTime;
  await new Promise(r => setTimeout(r, 1100)); // `updated` has second resolution
  const up = await upload(tokens.editor, { name: 'later.webp' });
  const after = await api('/api/portal/media?since=' + encodeURIComponent(stamp), { token: tokens.contributor });
  assert.deepEqual(after.json.items.map(i => i.id), [up.id]);
  assert.equal((await api('/api/portal/media?since=garbage', { token: tokens.editor })).status, 400);

  assert.equal((await api('/api/portal/media/' + up.id, { method: 'DELETE', token: tokens.contributor })).status, 403);
  const del = await api('/api/portal/media/' + up.id, { method: 'DELETE', token: tokens.editor });
  assert.equal(del.status, 200);
  assert.equal(del.json.deleted, true);
  assert.equal((await raw('/api/portal/media/' + up.id, tokens.editor)).status, 404);
  const listed = (await api('/api/portal/media', { token: tokens.editor })).json.items.find(i => i.id === up.id);
  assert.equal(listed.deleted, true);
  assert.equal((await api('/api/portal/media/' + randomUUID(), { method: 'DELETE', token: tokens.editor })).status, 404);
});

test('media: clients cannot reach the collection or its files directly', async () => {
  const list = await api('/api/collections/media/records', { token: tokens.admin });
  assert.ok(list.status === 403 || list.status === 404, `status ${list.status}`);
});
