/// <reference path="../pb_data/types.d.ts" />
// Media files stored in PocketBase (MediaRef kind Server: its ServerFileId is the `uuid` here). A media record is immutable: new
// content is a new uuid, so there is no version column. Like the other portal collections it has NO api rules: clients go through
// /api/portal/media (pb_hooks/portal.pb.js), which checks the role, the type and the size. The file field's own size cap is only a
// ceiling; the working limit is PORTAL_MEDIA_MAX_MB (default 500) enforced in portal_media.js.
migrate((app) => {
  const collection = new Collection({
    type: "base",
    name: "media",
    fields: [
      { type: "text", name: "uuid", required: true, min: 36, max: 36 },
      { type: "text", name: "name", required: true, max: 255 },
      { type: "text", name: "mime", required: true, max: 100 },
      { type: "number", name: "size", required: true, min: 1, onlyInt: true },
      { type: "text", name: "md5", required: true, min: 32, max: 32 },
      { type: "bool", name: "deleted" },
      { type: "file", name: "file", required: true, maxSelect: 1, maxSize: 2147483648, protected: true },
      { type: "autodate", name: "created", onCreate: true },
      { type: "autodate", name: "updated", onCreate: true, onUpdate: true },
    ],
    indexes: [
      "CREATE UNIQUE INDEX idx_media_uuid ON media (uuid)",
      "CREATE INDEX idx_media_updated ON media (updated)",
    ],
  });
  app.save(collection);
}, (app) => {
  app.delete(app.findCollectionByNameOrId("media"));
});
