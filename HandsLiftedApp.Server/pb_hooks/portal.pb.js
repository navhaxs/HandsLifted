/// <reference path="../pb_data/types.d.ts" />
// The portal's two endpoints. Handlers cannot see outer variables in PocketBase's JS runtime, so the logic is in portal_lib.js
// and loaded inside each handler.

routerAdd("GET", "/api/portal/pull", (e) => {
  return require(`${__hooks}/portal_lib.js`).pull(e);
}, $apis.requireAuth());

routerAdd("POST", "/api/portal/push", (e) => {
  return require(`${__hooks}/portal_lib.js`).push(e);
}, $apis.requireAuth());

// Media files (portal_media.js). The body limit is the ceiling for the multipart upload; the real, configurable limit
// (PORTAL_MEDIA_MAX_MB) is checked in the handler.
routerAdd("POST", "/api/portal/media", (e) => {
  return require(`${__hooks}/portal_media.js`).upload(e);
}, $apis.requireAuth(), $apis.bodyLimit(2147483648 + 1048576));

routerAdd("GET", "/api/portal/media", (e) => {
  return require(`${__hooks}/portal_media.js`).list(e);
}, $apis.requireAuth());

routerAdd("GET", "/api/portal/media/{id}", (e) => {
  return require(`${__hooks}/portal_media.js`).download(e);
}, $apis.requireAuth());

routerAdd("DELETE", "/api/portal/media/{id}", (e) => {
  return require(`${__hooks}/portal_media.js`).remove(e);
}, $apis.requireAuth());
