// Run with node --test tests/viewer.test.cjs. Test the exact code shipped in the HTML.
const { readFileSync } = require("node:fs");
const { join } = require("node:path");
const vm = require("node:vm");
const test = require("node:test");
const assert = require("node:assert/strict");
const html = readFileSync(join(__dirname, "../viewer/index.html"), "utf8");
const model = html.match(/<script id="model">([\s\S]*?)<\/script>/)[1];
const { readScan, decodeReport, summaryText, normalizeHash } = vm.runInNewContext(
  model + "\n({ readScan, decodeReport, summaryText, normalizeHash })", { TextDecoder }
);
const scan = files => readScan({ mode:"scan", files });
const record = (...statuses) => ({ path:"item.dll", results:statuses.map(status => ({ status })) });

test("one mixed file counts once and keeps the unresolved checks", () => {
  const { files, totals } = scan([record("PATCHED", "ORIGINAL", "MISSING", "SKIPPED", "PATCHED")]);
  assert.equal(totals.flagged, 1);
  assert.equal(totals.uncertain, 0);
  assert.equal(files[0].reason, "mixed");
  assert.equal(files[0].flagged, 2);
  assert.equal(files[0].uncertain, 2);
  assert.equal(files[0].quiet, 1);
});

test("empty or incomplete checks never earn a no-flags label", () => {
  const { files, totals } = scan([record(), record("MISSING"), record("SKIPPED"), record("ORIGINAL","MISSING")]);
  assert.equal(totals.uncertain, 4);
  assert.equal(files[3].reason, "partial");
  assert.equal(scan([]).files.length, 0);
});

test("flags come first, then uncertain, then original-only", () => {
  const { files } = scan([record("ORIGINAL"),record("MISSING"),record("PATCHED")]);
  assert.equal(files.map(f => f.group).join(","), "flagged,uncertain,quiet");
  assert.equal(files[2].index, 0);
});

test("reject non-scan input and unsupported statuses without partial results", () => {
  for (const value of [null, {}, {mode:"apply",files:[]}, {mode:"list",files:[]},
    {mode:"scan",files:{}}, {mode:"scan",files:[record("ORIGINAL"),null]}]) {
    assert.throws(() => readScan(value), /invalid/);
  }
  for (const value of ["__proto__", "constructor", "UNKNOWN", null, 2, ["PATCHED"]]) {
    assert.throws(() => scan([record(value)]), /invalid/);
  }
  assert.throws(() => scan([{path:"folder/",results:[]}]), /invalid/);
  assert.throws(() => scan(new Array(5001).fill(record())), /tooMany/);
});

test("display names strip folders, direction overrides and control characters", () => {
  const { files } = scan([
    {path:"C:\\Users\\secret\\\u202efile.dll",results:[]},
    {path:"/home/secret/\n文件.exe",results:[]}
  ]);
  assert.equal(files[0].name, "file.dll");
  assert.equal(files[1].name, "文件.exe");
  assert.doesNotMatch(JSON.stringify(files), /secret/);
});

test("export includes sample marker and aggregate counts, never report text", () => {
  const data = scan([{path:"/PRIVATE/SECRET.dll",results:[
    {status:"PATCHED", pattern:"SENSITIVE", offsets:["0x1234"]}
  ]}]);
  const out = summaryText(data, true, k => k);
  assert.match(out, /demo/);
  assert.match(out, /flagged: 1/);
  assert.doesNotMatch(out, /PRIVATE|SECRET|SENSITIVE|0x1234/);
  assert.doesNotMatch(JSON.stringify(data), /PRIVATE|SENSITIVE|0x1234/);
});

test("UTF-8 and BOM-marked Windows PowerShell UTF-16 reports import identically", () => {
  const text = JSON.stringify({mode:"scan", files:[{path:"测试.exe",results:[]}]});
  const utf16 = Buffer.from("\ufeff" + text, "utf16le");
  for (const input of [Buffer.from(text), Buffer.from("\ufeff"+text), utf16, Buffer.from(utf16).swap16()]) {
    assert.equal(readScan(decodeReport(input)).files[0].name, "测试.exe");
  }
  assert.throws(() => decodeReport(Buffer.from([0xff,0xff])));
});

test("SHA-256 input accepts exactly one full hex digest", () => {
  const hash = "Ab0F".repeat(16);
  assert.equal(normalizeHash(" \n"+hash+"\r\n"), hash.toLowerCase());
  for (const s of ["", hash.slice(1), hash+"F", "x"+hash.slice(1), hash+"  file.dll"]) {
    assert.equal(normalizeHash(s), null);
  }
});

test("viewer is self-contained with no remote script, stylesheet or connect permission", () => {
  assert.match(html, /connect-src 'none'/);
  assert.doesNotMatch(html, /<script[^>]*src=|<link[^>]*rel="stylesheet"|@import\s/);
});
