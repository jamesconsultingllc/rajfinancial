// ============================================================================
// Load guard for the accessibility scan self-test
// ============================================================================
// Installed first in every self-test process: by bootstrap.js in the
// verifier, by cucumber.config.js in the Cucumber child and by the verifier's
// discovery children, before any support code loads. It refuses, before the
// module is evaluated, to load the suite's ordinary support code (anything
// under support/ except the World and the scan helper, also through a file
// or folder linked from inside it) or the .env loader
// (dotenv, requested by name or loaded from any node_modules/dotenv or from
// the package the suite would load), so a stray import cannot read .env or
// register the suite's global hooks. It also refuses to install if such a
// module was already loaded. Paths are compared in one letter case on every
// platform: Windows and macOS disks are usually case-insensitive, so a
// differently cased path loads the same file. The World and the scan helper
// are allowed only where both the resolved path and the identity on disk
// match theirs. Windows 8.3 short names are not expanded: the guard is for
// accidental imports, which use long relative paths or package names.
// Covers CommonJS loads, which is how Cucumber loads `require` paths and how
// ts-node compiles imports; the self-test config uses no ESM `import` paths.
// ============================================================================

const fs = require("node:fs");
const Module = require("node:module");
const path = require("node:path");

const LOAD_GUARD_MESSAGE =
  "The accessibility scan self-test refused to load the suite's support code or the .env loader.";
const WRONG_ROOT_MESSAGE =
  "The accessibility scan self-test load guard must be given the tests/e2e directory.";
const ALLOWED_SUPPORT = ["support/world.ts", "support/helpers/accessibility-scan.ts"];
const DOTENV_PACKAGE = "dotenv";
const DOTENV_SEGMENT = `${path.sep}node_modules${path.sep}${DOTENV_PACKAGE}${path.sep}`;
const GUARDED_ROOT = Symbol.for("rajfinancial.accessibility-scan-selftest.load-guard-root");

const normalize = (file) => path.normalize(file).toLowerCase();

/**
 * The file's identity on disk (device and inode), or undefined when it cannot
 * be read or the file system reports no inode.
 */
const identity = (file) => {
  try {
    const { dev, ino } = fs.statSync(file, { bigint: true });
    return ino === 0n ? undefined : `${dev}:${ino}`;
  } catch {
    return undefined;
  }
};

/** True when the file is a package.json naming the dotenv package (read, not loaded). */
const namesDotenv = (file) => {
  try {
    return JSON.parse(fs.readFileSync(file, "utf8")).name === DOTENV_PACKAGE;
  } catch {
    return false;
  }
};

/**
 * The path with symlinks and junctions resolved, as the CommonJS loader
 * resolves module filenames (e.g. macOS's /var is /private/var), normalized.
 * A path that cannot be resolved (e.g. a built-in module name) is only
 * normalized. Memoized: the loader asks again on every require.
 */
const canonicalPaths = new Map();
const canonical = (file) => {
  const known = canonicalPaths.get(file);
  if (known !== undefined) {
    return known;
  }
  if (path.isAbsolute(file)) {
    try {
      const resolved = normalize(fs.realpathSync(file));
      canonicalPaths.set(file, resolved);
      return resolved;
    } catch {
      // Not on disk: compared as written.
    }
  }
  return normalize(file);
};

/**
 * Every file under the directory, following links into directories and
 * guarding against link cycles, as resolved paths. A file or directory
 * linked from inside it resolves outside it, so the loader reports a path a
 * prefix check would miss.
 */
const filesUnder = (dir) => {
  const files = new Set();
  const visited = new Set();
  const visit = (current) => {
    // By identity where the disk has one: paths compare in one letter case,
    // which on a case-sensitive disk would merge two directories.
    const real = identity(current) ?? canonical(current);
    if (visited.has(real)) {
      return;
    }
    visited.add(real);
    let entries;
    try {
      entries = fs.readdirSync(current);
    } catch {
      return;
    }
    for (const name of entries) {
      const entry = path.join(current, name);
      let stat;
      try {
        stat = fs.statSync(entry);
      } catch {
        // A broken link: nothing to load.
        continue;
      }
      if (stat.isDirectory()) {
        visit(entry);
      } else {
        files.add(canonical(entry));
      }
    }
  };
  visit(dir);
  return files;
};

/**
 * Makes every later CommonJS load refuse the suite's support code and dotenv.
 *
 * @param {string} e2eRoot - The tests/e2e directory whose support/ is guarded
 *   (through a symlink or junction too: paths are compared as given and resolved).
 * @throws {Error} With a fixed message when the directory does not contain
 *   the World and the scan helper, or such a module is already loaded.
 */
function installLoadGuard(e2eRoot) {
  // A wrong directory would make the support/ check match nothing.
  if (!ALLOWED_SUPPORT.every((file) => fs.existsSync(path.join(e2eRoot, file)))) {
    throw new Error(WRONG_ROOT_MESSAGE);
  }
  const root = canonical(e2eRoot);
  // Resolved itself too, in case support/ is a link.
  const supportDir = canonical(path.join(e2eRoot, "support")) + path.sep;
  // The World and the scan helper by resolved path and by identity on disk:
  // a differently cased path to them (on a case-insensitive disk) is allowed,
  // and neither another file that folds to the same path (on a case-sensitive
  // disk) nor a link or colliding file ID elsewhere in support/ is. Where the
  // disk reports no identity they are refused too.
  const allowedFiles = ALLOWED_SUPPORT.map((file) => path.join(e2eRoot, file));
  const allowedPaths = new Set(allowedFiles.map(canonical));
  const allowedIds = new Set(allowedFiles.map(identity).filter((id) => id !== undefined));
  const isAllowed = (file) => allowedPaths.has(canonical(file)) && allowedIds.has(identity(file));
  // Files reached through links inside support/ (a linked file or folder).
  const supportFiles = filesUnder(path.join(e2eRoot, "support"));
  // The dotenv package the suite would load, where it really is: a linked
  // install resolves outside node_modules. Found from its main module (not
  // loaded) up to the package.json naming it, whatever the package exports.
  let dotenvDir;
  try {
    let dir = path.dirname(require.resolve(DOTENV_PACKAGE, { paths: [e2eRoot] }));
    while (!namesDotenv(path.join(dir, "package.json")) && path.dirname(dir) !== dir) {
      dir = path.dirname(dir);
    }
    if (namesDotenv(path.join(dir, "package.json"))) {
      dotenvDir = canonical(dir) + path.sep;
    }
  } catch {
    // Not installed there: requests by name are still refused.
  }
  const inSupport = (file) => file.startsWith(supportDir) || supportFiles.has(file);
  const inDotenv = (file) =>
    file.includes(DOTENV_SEGMENT) || (dotenvDir !== undefined && file.startsWith(dotenvDir));
  // Both as Node reports it and resolved (e.g. a linked dotenv under
  // --preserve-symlinks lies outside node_modules once resolved).
  const refused = (file) => {
    const forms = [normalize(file), canonical(file)];
    return forms.some(inDotenv) || (forms.some(inSupport) && !isAllowed(file));
  };
  // The package by name, before it resolves anywhere (e.g. "dotenv/config").
  // npm names are lowercase, and a case-insensitive disk resolves any case.
  const requestsDotenv = (request) => {
    const lower = request.toLowerCase();
    const name = process.platform === "win32" ? lower.replace(/\\/g, "/") : lower;
    return name === DOTENV_PACKAGE || name.startsWith(`${DOTENV_PACKAGE}/`);
  };
  if (Object.keys(Module._cache).some(refused)) {
    throw new Error(LOAD_GUARD_MESSAGE);
  }
  const load = Module._load;
  Module._load = function guardedLoad(request, parent, isMain) {
    if (typeof request === "string" && requestsDotenv(request)) {
      throw new Error(LOAD_GUARD_MESSAGE);
    }
    let filename;
    try {
      filename = Module._resolveFilename(request, parent, isMain);
    } catch {
      // Unresolvable: let Node report it as usual.
      return load.apply(this, arguments);
    }
    if (refused(filename)) {
      throw new Error(LOAD_GUARD_MESSAGE);
    }
    return load.apply(this, arguments);
  };
  Module._load[GUARDED_ROOT] = root;
}

/**
 * True when the current CommonJS loader is this guard for the given root.
 *
 * @param {string} e2eRoot - The tests/e2e directory (or a link to it).
 * @returns {boolean}
 */
function isLoadGuardInstalled(e2eRoot) {
  return Module._load[GUARDED_ROOT] === canonical(e2eRoot);
}

module.exports = { installLoadGuard, isLoadGuardInstalled, LOAD_GUARD_MESSAGE, WRONG_ROOT_MESSAGE };
