import { test } from 'node:test';
import assert from 'node:assert/strict';
import { kindOfName, kindOfItem, formatSize, problemWith, refOf, serverIdOf, assetPathOf, pickableImages, ACCEPT, cleanDrivePath, driveRefOf, drivePathOf } from '../wwwroot/media-model.js';

test('kind by file name, case-insensitive', () => {
  assert.equal(kindOfName('Background.PNG'), 'image');
  assert.equal(kindOfName('loop.mp4'), 'video');
  assert.equal(kindOfName('chime.m4a'), 'audio');
  assert.equal(kindOfName('Brand.woff2'), 'font');
  assert.equal(kindOfName('run.exe'), null);
  assert.equal(kindOfName('noextension'), null);
  assert.ok(ACCEPT.includes('.png') && ACCEPT.includes('.woff2'));
});

test('kind by the mime type the server decided', () => {
  assert.equal(kindOfItem({ mime: 'image/jpeg' }), 'image');
  assert.equal(kindOfItem({ mime: 'video/quicktime' }), 'video');
  assert.equal(kindOfItem({ mime: 'font/ttf' }), 'font');
  assert.equal(kindOfItem({ mime: 'application/zip' }), null);
});

test('sizes read naturally', () => {
  assert.equal(formatSize(500), '500 B');
  assert.equal(formatSize(2048), '2 KB');
  assert.equal(formatSize(5 * 1048576), '5.0 MB');
  assert.equal(formatSize(3 * 1073741824), '3.00 GB');
});

test('files that cannot be uploaded say why', () => {
  assert.match(problemWith({ name: 'a.exe', size: 5 }), /not accepted/);
  assert.match(problemWith({ name: 'a.png', size: 0 }), /empty/);
  assert.equal(problemWith({ name: 'a.png', size: 5 }), null);
});

test('a server item becomes a Server MediaRef, and only that comes back as an id and asset path', () => {
  const item = { id: '11111111-1111-1111-1111-111111111111', name: 'bg.png', md5: 'ab'.repeat(16), mime: 'image/png' };
  const ref = refOf(item);
  assert.deepEqual(ref, { kind: 'Server', name: 'bg.png', md5: item.md5, serverFileId: item.id });
  assert.equal(serverIdOf(ref), item.id);
  assert.equal(assetPathOf(ref), 'media://' + item.id);
  assert.equal(serverIdOf({ kind: 'Local', name: 'x.png' }), null);
  assert.equal(assetPathOf(null), null);
  assert.equal(assetPathOf({ kind: 'Drive', name: 'x', driveFileId: 'abc' }), null);
});

test('the background picker lists live images by name', () => {
  const items = [
    { id: '1', name: 'b.png', mime: 'image/png' }, { id: '2', name: 'a.jpg', mime: 'image/jpeg' },
    { id: '3', name: 'loop.mp4', mime: 'video/mp4' }, { id: '4', name: 'gone.png', mime: 'image/png', deleted: true },
  ];
  assert.deepEqual(pickableImages(items).map(i => i.id), ['2', '1']);
});

test('a Drive path is tidied and anything that could leave the Drive folder is refused', () => {
  assert.equal(cleanDrivePath('  Backgrounds\\cross.png '), 'Backgrounds/cross.png');
  assert.equal(cleanDrivePath('/a//b/./c.mp4/'), 'a/b/c.mp4');
  assert.equal(cleanDrivePath(''), null);
  assert.equal(cleanDrivePath('../secret.png'), null);
  assert.equal(cleanDrivePath('a/../b.png'), null);
  assert.equal(cleanDrivePath('C:/Users/x.png'), null);
  assert.equal(cleanDrivePath('https://drive.google.com/x'), null);
});

test('a Drive reference carries the path and the file name, and is not loaded by the page', () => {
  const ref = driveRefOf('Backgrounds/cross.png');
  assert.deepEqual(ref, { kind: 'Drive', name: 'cross.png', driveRelativePath: 'Backgrounds/cross.png' });
  assert.equal(drivePathOf(ref), 'Backgrounds/cross.png');
  assert.equal(drivePathOf({ kind: 'Server', name: 'x' }), '');
  assert.equal(assetPathOf(ref), null);
  assert.equal(driveRefOf('..'), null);
});
