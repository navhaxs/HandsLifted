// Media files (MediaRef kind Server). A media item is immutable and addressed by a client-generated UUID, like every portal record,
// so a desktop can create one offline and upload it later; uploading the same id again with the same md5 is a no-op.
//
//   POST   /api/portal/media          multipart: id, name, md5, file          admin/editor   -> item JSON (201, or 200 when it exists)
//   GET    /api/portal/media?since=   -> {serverTime, items:[...]}             any signed-in role
//   GET    /api/portal/media/{id}     -> the bytes (Range supported)           any signed-in role
//   DELETE /api/portal/media/{id}     soft delete (the file is kept)           admin/editor
//
// item = {id, name, mime, size, md5, updatedAt, deleted}. The md5 is declared by the client and NOT recomputed here (PocketBase's
// JS runtime cannot hash binary data); every reader verifies it after download (IMediaStore.CheckAsync), so a wrong one is caught.

const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
const MD5 = /^[0-9a-f]{32}$/i;

// What may be uploaded. The type is decided by the extension (the bytes are not inspected) and the file is always served with this
// type plus nosniff and as an attachment, so a renamed file cannot run as a page.
const MIME = {
  png: "image/png", jpg: "image/jpeg", jpeg: "image/jpeg", gif: "image/gif", webp: "image/webp", bmp: "image/bmp",
  mp4: "video/mp4", m4v: "video/mp4", webm: "video/webm", mov: "video/quicktime", mkv: "video/x-matroska",
  mp3: "audio/mpeg", wav: "audio/wav", ogg: "audio/ogg", m4a: "audio/mp4",
  ttf: "font/ttf", otf: "font/otf", woff: "font/woff", woff2: "font/woff2",
};

function maxBytes() {
  const mb = parseInt($os.getenv("PORTAL_MEDIA_MAX_MB") || "500", 10);
  return (mb > 0 ? mb : 500) * 1024 * 1024;
}

function iso(dateTime) {
  return dateTime.string().replace(" ", "T");
}

function toItem(record) {
  return {
    id: record.getString("uuid"),
    name: record.getString("name"),
    mime: record.getString("mime"),
    size: record.getInt("size"),
    md5: record.getString("md5"),
    updatedAt: iso(record.getDateTime("updated")),
    deleted: record.getBool("deleted"),
  };
}

function find(uuid) {
  try {
    return $app.findFirstRecordByData("media", "uuid", uuid);
  } catch (err) {
    return null;
  }
}

function requireEditor(e) {
  const role = e.auth.getString("role");
  if (role !== "admin" && role !== "editor") throw new ForbiddenError("Your role cannot change media");
}

/** The file name without any folder part, trimmed to something safe to show and to send in a header. */
function cleanName(raw) {
  const name = String(raw || "").split(/[\\/]/).pop().replace(/[\u0000-\u001f"]/g, "").trim();
  return name.slice(0, 255);
}

function upload(e) {
  requireEditor(e);
  const body = e.requestInfo().body;
  const id = String(body.id || "");
  const md5 = String(body.md5 || "").toLowerCase();
  if (!UUID.test(id)) throw new BadRequestError("id must be a UUID");
  if (!MD5.test(md5)) throw new BadRequestError("md5 must be 32 hex characters");

  const files = e.findUploadedFiles("file");
  if (!files || files.length !== 1 || !files[0]) throw new BadRequestError("Send exactly one file in the 'file' field");
  const file = files[0];

  const name = cleanName(body.name || file.originalName);
  if (!name) throw new BadRequestError("name is required");
  const dot = name.lastIndexOf(".");
  const ext = dot >= 0 ? name.slice(dot + 1).toLowerCase() : "";
  const mime = MIME[ext];
  if (!mime) throw new BadRequestError("Files of type ." + ext + " are not accepted");
  if (file.size < 1) throw new BadRequestError("The file is empty");
  if (file.size > maxBytes()) throw new BadRequestError("The file is larger than " + Math.floor(maxBytes() / 1048576) + " MB");

  const existing = find(id);
  if (existing) {
    // retrying an upload that already succeeded is fine; anything else would change what a reference points at
    if (existing.getString("md5") === md5 && !existing.getBool("deleted")) return e.json(200, toItem(existing));
    throw new ApiError(409, "Media " + id + " already exists with different content: use a new id", {});
  }

  const record = new Record($app.findCollectionByNameOrId("media"));
  record.set("uuid", id);
  record.set("name", name);
  record.set("mime", mime);
  record.set("size", file.size);
  record.set("md5", md5);
  record.set("deleted", false);
  record.set("file", file);
  $app.save(record);
  return e.json(201, toItem(record));
}

function list(e) {
  const query = e.requestInfo().query;
  let filter = "uuid != ''";
  const params = {};
  if (query.since) {
    const since = new Date(String(query.since));
    if (isNaN(since.getTime())) throw new BadRequestError("since is not a date");
    filter = "updated >= {:since}";
    params.since = since.toISOString().replace("T", " ");
  }
  const serverTime = new Date().toISOString();
  const items = $app.findRecordsByFilter("media", filter, "updated", 10000, 0, params).map(toItem);
  return e.json(200, { serverTime: serverTime, items: items });
}

function download(e) {
  const id = e.request.pathValue("id");
  const record = UUID.test(id) ? find(id) : null;
  if (!record || record.getBool("deleted")) throw new NotFoundError("No such media");

  const mime = record.getString("mime");
  const name = record.getString("name");
  const header = e.response.header();
  header.set("Content-Type", mime);
  header.set("X-Content-Type-Options", "nosniff");
  header.set("Content-Disposition", "attachment; filename*=UTF-8''" + encodeURIComponent(name));
  header.set("ETag", '"' + record.getString("md5") + '"');
  header.set("Cache-Control", "private, max-age=31536000, immutable"); // a media id never changes content

  // Served from the data dir's local storage folder (os.DirFS gives Range and conditional-request support). Files kept in an
  // S3 bucket (a PocketBase setting) would need a different reader here.
  return e.fileFS($os.dirFS($app.dataDir() + "/storage"), record.baseFilesPath() + "/" + record.getString("file"));
}

function remove(e) {
  requireEditor(e);
  const id = e.request.pathValue("id");
  const record = UUID.test(id) ? find(id) : null;
  if (!record) throw new NotFoundError("No such media");
  if (!record.getBool("deleted")) {
    record.set("deleted", true);
    $app.save(record);
  }
  return e.json(200, toItem(record));
}

module.exports = { upload, list, download, remove };
