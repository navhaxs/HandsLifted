/// <reference path="../pb_data/types.d.ts" />
// The portal's two endpoints. Handlers cannot see outer variables in PocketBase's JS runtime, so the logic is in portal_lib.js
// and loaded inside each handler.

routerAdd("GET", "/api/portal/pull", (e) => {
  return require(`${__hooks}/portal_lib.js`).pull(e);
}, $apis.requireAuth());

routerAdd("POST", "/api/portal/push", (e) => {
  return require(`${__hooks}/portal_lib.js`).push(e);
}, $apis.requireAuth());
