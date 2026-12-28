const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");

const bundlePath = path.join(__dirname, "dist", "memorypack-bundle.cjs");
const fixturesDir = path.join(__dirname, "fixtures");
const bundle = require(bundlePath);
const manifest = JSON.parse(fs.readFileSync(path.join(fixturesDir, "manifest.json"), "utf8"));
const routeConfig = JSON.parse(fs.readFileSync(path.join(__dirname, "routes.json"), "utf8"));
const routes = routeConfig.routes;

assert.ok(Array.isArray(manifest) && manifest.length > 0, "fixture manifest must be a non-empty array");

const manifestNames = manifest.map((fixture) => fixture.name ?? fixture.Name);
assert.ok(manifestNames.every((name) => typeof name === "string" && name.length > 0),
  "every manifest fixture must have a name");
assert.equal(new Set(manifestNames).size, manifestNames.length, "manifest fixture names must be unique");

const namesFromFiles = (extension) => fs.readdirSync(fixturesDir)
  .filter((file) => file.endsWith(extension))
  .map((file) => file.slice(0, -extension.length))
  .sort();
const sortedManifestNames = [...manifestNames].sort();
assert.deepStrictEqual(sortedManifestNames, namesFromFiles(".bin"),
  "manifest fixture names must match the .bin files");
assert.deepStrictEqual(sortedManifestNames, namesFromFiles(".expected.json"),
  "manifest fixture names must match the .expected.json files");

function routeMatches(template, url, routePrefix) {
  const parsedUrl = new URL(url, "http://localhost");
  let pathname = parsedUrl.pathname.replace(/^\/+|\/+$/g, "");
  const prefix = (routePrefix ?? "api").replace(/^\/+|\/+$/g, "");
  if (prefix && pathname.toLowerCase().startsWith(`${prefix.toLowerCase()}/`))
    pathname = pathname.slice(prefix.length + 1);
  else if (pathname.toLowerCase() === prefix.toLowerCase())
    pathname = "";

  const routeSegments = template.replace(/^\/+|\/+$/g, "").split("/").filter(Boolean);
  const pathSegments = pathname.split("/").filter(Boolean);
  return routeSegments.length === pathSegments.length && routeSegments.every((segment, index) =>
    /^\{[^/{}]+\}$/.test(segment) ? pathSegments[index].length > 0 :
      segment.toLowerCase() === pathSegments[index].toLowerCase());
}

for (const fixture of manifest) {
  const name = fixture.name ?? fixture.Name;
  const method = fixture.method ?? fixture.Method;
  const url = fixture.url;
  const binPath = path.join(fixturesDir, `${name}.bin`);
  const expectedPath = path.join(fixturesDir, `${name}.expected.json`);
  const bytes = fs.readFileSync(binPath);
  const expected = JSON.parse(fs.readFileSync(expectedPath, "utf8"));
  const result = bundle.decodeResponse({
    method,
    url,
    bytes
  });
  const route = routes.find((candidate) =>
    candidate.method.toUpperCase() === method.toUpperCase() &&
    routeMatches(candidate.template, url, routeConfig.routePrefix));

  assert.equal(result.outcome, "decoded", `${name}: ${JSON.stringify(result)}`);
  assert.ok(route, `${name}: no routes.json entry matches ${method} ${url}`);
  assert.equal(result.body.meta.type, route.type, `${name}: decoded type metadata`);
  assert.equal(result.body.meta.shape, route.shape, `${name}: decoded shape metadata`);
  assert.deepStrictEqual(result.body.meta.warnings, [], `${name}: decoder warnings`);
  assert.deepStrictEqual(result.body.decoded, expected, name);
}

const negativeFixture = manifest.find((fixture) => {
  const name = fixture.name ?? fixture.Name;
  return name.endsWith("get-assets-id");
}) ?? manifest[0];
const negativeName = negativeFixture.name ?? negativeFixture.Name;
const negativeBytes = fs.readFileSync(path.join(fixturesDir, `${negativeName}.bin`));
const corruptedBytes = new Uint8Array(negativeBytes.length + 3);
corruptedBytes.set(negativeBytes);
const corruptedResult = bundle.decodeResponse({
  method: negativeFixture.method ?? negativeFixture.Method,
  url: negativeFixture.url,
  bytes: corruptedBytes
});
assert.equal(corruptedResult.outcome, "decoded", "corrupted fixture remains decodable for warning check");
assert.ok(corruptedResult.body.meta.warnings.length > 0,
  "corrupted fixture must produce a decode warning");

console.log(`Decoded ${manifest.length} MemoryPack fixtures successfully.`);
