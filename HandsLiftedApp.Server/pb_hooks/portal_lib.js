// Portal sync logic (the contract in HandsLiftedApp.Portal/Records.cs: RecordEnvelope, PullResponse, PushRequest, PushResult).
// Optimistic concurrency: a push carries the version the client last saw (0 for a brand-new record). It is accepted only when that
// equals the server's current version, which then increases by one; otherwise it is rejected with the server's copy.

const COLLECTIONS = ["songs", "themes", "plans", "fonts"];
const EDITOR_ONLY = ["songs", "themes", "fonts"]; // plans may be written by every signed-in role
const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
const SCHEMA_VERSION = 1;

function iso(dateTime) {
  return dateTime.string().replace(" ", "T");
}

function titleOf(collection, data) {
  const value = collection === "fonts" ? data.family : collection === "songs" ? data.title : data.name;
  return typeof value === "string" ? value.slice(0, 200) : "";
}

/** The stored record as an envelope; the server owns meta, so it is rewritten from the columns. */
function toEnvelope(collection, record) {
  const data = JSON.parse(record.getString("data"));
  const meta = {
    id: record.getString("uuid"),
    version: record.getInt("version"),
    updatedAt: iso(record.getDateTime("updated")),
    deleted: record.getBool("deleted"),
  };
  data.meta = meta;
  return { collection: collection, meta: meta, data: data };
}

function find(collection, uuid) {
  try {
    return $app.findFirstRecordByData(collection, "uuid", uuid);
  } catch (err) {
    return null;
  }
}

function canWrite(auth, collection) {
  if (EDITOR_ONLY.indexOf(collection) < 0) return true;
  const role = auth.getString("role");
  return role === "admin" || role === "editor";
}

function pull(e) {
  const query = e.requestInfo().query;
  const requested = query.collections ? String(query.collections).split(",") : COLLECTIONS;
  const names = requested.filter((name) => COLLECTIONS.indexOf(name) >= 0);
  const serverTime = new Date().toISOString();

  let filter = "uuid != ''";
  const params = {};
  if (query.since) {
    const since = new Date(String(query.since));
    if (isNaN(since.getTime())) throw new BadRequestError("since is not a date");
    filter = "updated >= {:since}";
    params.since = since.toISOString().replace("T", " ");
  }

  const records = [];
  for (const name of names) {
    for (const record of $app.findRecordsByFilter(name, filter, "updated", 10000, 0, params)) {
      records.push(toEnvelope(name, record));
    }
  }
  return e.json(200, { serverTime: serverTime, records: records, schemaVersion: SCHEMA_VERSION });
}

function push(e) {
  const body = JSON.parse(JSON.stringify(e.requestInfo().body));
  if (!body || !Array.isArray(body.records)) throw new BadRequestError("records must be an array");

  const results = [];
  for (const item of body.records) {
    const id = item && item.meta && item.meta.id;
    const reject = (message, serverCopy) => {
      const result = { id: id || "", outcome: "Rejected", message: message };
      if (serverCopy) result.serverCopy = serverCopy;
      results.push(result);
    };

    if (!item || COLLECTIONS.indexOf(item.collection) < 0) { reject("Unknown collection"); continue; }
    if (typeof id !== "string" || !UUID.test(id)) { reject("meta.id must be a UUID"); continue; }
    if (!item.data || typeof item.data !== "object") { reject("data is required"); continue; }
    if (!canWrite(e.auth, item.collection)) { reject("Your role cannot change " + item.collection); continue; }

    const sentVersion = item.meta.version || 0;
    const existing = find(item.collection, id);

    if (existing && existing.getInt("version") !== sentVersion) {
      reject("Server copy is newer", toEnvelope(item.collection, existing));
      continue;
    }
    if (!existing && sentVersion !== 0) { reject("Unknown record: a new record must have version 0"); continue; }

    const record = existing || new Record($app.findCollectionByNameOrId(item.collection));
    const data = item.data;
    delete data.meta; // stored from the columns, never trusted from the client
    record.set("uuid", id);
    record.set("version", sentVersion + 1);
    record.set("deleted", item.meta.deleted === true);
    record.set("title", titleOf(item.collection, data));
    record.set("data", data);
    $app.save(record);
    results.push({ id: id, outcome: "Accepted", newVersion: sentVersion + 1 });
  }
  return e.json(200, { results: results, schemaVersion: SCHEMA_VERSION });
}

module.exports = { pull, push };
