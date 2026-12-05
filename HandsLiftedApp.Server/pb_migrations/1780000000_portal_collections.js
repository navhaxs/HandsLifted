/// <reference path="../pb_data/types.d.ts" />
// Portal collections. Every portal record (song, theme, plan, font) is stored as the contract's JSON in `data`, next to the few
// columns the server itself needs: the client-generated `uuid`, the optimistic-concurrency `version` and the soft `deleted` flag.
// PocketBase's own 15-character id is not used by clients. All four collections have NO api rules (superuser only): clients go
// through /api/portal/pull and /api/portal/push (pb_hooks/portal.pb.js), which enforce versions and roles.
migrate((app) => {
  const users = app.findCollectionByNameOrId("users");
  users.fields.add(new SelectField({ name: "role", values: ["admin", "editor", "contributor"], maxSelect: 1 }));
  app.save(users);

  for (const name of ["songs", "themes", "plans", "fonts"]) {
    const collection = new Collection({
      type: "base",
      name: name,
      fields: [
        { type: "text", name: "uuid", required: true, min: 36, max: 36 },
        { type: "number", name: "version", required: true, min: 1, onlyInt: true },
        { type: "bool", name: "deleted" },
        { type: "text", name: "title" },
        { type: "json", name: "data", required: true, maxSize: 2000000 },
        { type: "autodate", name: "created", onCreate: true },
        { type: "autodate", name: "updated", onCreate: true, onUpdate: true },
      ],
      indexes: [
        "CREATE UNIQUE INDEX idx_" + name + "_uuid ON " + name + " (uuid)",
        "CREATE INDEX idx_" + name + "_updated ON " + name + " (updated)",
      ],
    });
    app.save(collection);
  }
}, (app) => {
  for (const name of ["fonts", "plans", "themes", "songs"]) {
    app.delete(app.findCollectionByNameOrId(name));
  }
  const users = app.findCollectionByNameOrId("users");
  users.fields.removeByName("role");
  app.save(users);
});
