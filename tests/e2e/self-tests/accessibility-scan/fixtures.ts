// ============================================================================
// Synthetic pages for the accessibility scan step self-test
// ============================================================================
// Every page is local, inline and deterministic; nothing comes from a live
// run. The "blocking" page plants canary values so the verifier can prove that
// no page content reaches the step's diagnostics.
// ============================================================================

/** Origin the self-test serves fixtures from. `.invalid` never resolves. */
export const FIXTURE_ORIGIN = "https://accessibility-selftest.invalid";

/** Query string carried by every fixture URL; it must never appear in output. */
export const URL_CANARY = "canary-url-6e0f";

/** Planted text; it must never appear in output. */
export const CANARY_TEXT = "CANARY-TEXT-7f3a";

/** Planted element ID; it must never appear in output. */
export const CANARY_ID = "canary-id-91b2";

/** Values planted in fixture pages, URLs and errors that must never appear in output. */
export const CANARY_VALUES = [
  CANARY_TEXT,
  "canary.person@example.test",
  CANARY_ID,
  "CANARY-ACCT-5521",
  "CANARY-VALUE-3c1d",
  "canary-field",
  "CANARY-ERROR-9d2e",
  "CANARY-NAME-41aa",
  URL_CANARY,
] as const;

const TRANSPARENT_GIF =
  "data:image/gif;base64,R0lGODlhAQABAIAAAAAAAP///yH5BAEAAAAALAAAAAABAAEAAAIBRAA7";

function page(title: string, body: string, head = ""): string {
  return `<!doctype html><html lang="en"><head><meta charset="utf-8"><title>${title}</title>${head}</head><body>${body}</body></html>`;
}

const CLEAN_BODY =
  "<header><p>Synthetic header</p></header>" +
  "<main><h1>Synthetic clean page</h1><p>Plain synthetic paragraph.</p>" +
  '<form><label for="display-name">Display name</label><input id="display-name" type="text">' +
  '<button type="button">Save</button></form></main>' +
  "<footer><p>Synthetic footer</p></footer>";

/** Synthetic pages the self-test scenarios load from memory, by fixture name. */
export const FIXTURES: Readonly<Record<string, string>> = {
  clean: page("Self-test clean", CLEAN_BODY),

  // Infinite animations are ignored by the settle wait; the scan still runs.
  "clean-with-spinner": page(
    "Self-test clean with spinner",
    CLEAN_BODY.replace(
      "</main>",
      '<div role="status" aria-label="Synthetic progress" style="width:16px;height:16px;border:2px solid #000000;animation:spin 1s linear infinite"></div></main>'
    ),
    "<style>@keyframes spin{to{transform:rotate(360deg)}}</style>"
  ),

  blocking: page(
    "Self-test blocking",
    "<main><h1>Synthetic blocking page</h1>" +
      `<img src="${TRANSPARENT_GIF}" width="20" height="20" data-canary="canary.person@example.test">` +
      '<button id="canary-id-91b2" data-account="CANARY-ACCT-5521"></button>' +
      '<input type="text" name="canary-field" value="CANARY-VALUE-3c1d">' +
      '<p style="color:#777777;background-color:#888888;font-size:16px">CANARY-TEXT-7f3a</p>' +
      "</main>"
  ),

  // No main landmark or h1 (moderate) and a low maximum zoom (minor). No links
  // or headings, so neither bypass (serious) nor heading-order applies.
  "non-blocking": page(
    "Self-test non-blocking",
    "<div><p>Synthetic text outside any landmark.</p></div>",
    '<meta name="viewport" content="width=device-width, initial-scale=1, maximum-scale=3">'
  ),

  "needs-review": page(
    "Self-test needs review",
    "<main><h1>Synthetic review page</h1>" +
      '<p style="color:#777777;background-image:linear-gradient(90deg,#ffffff,#000000);font-size:16px">Synthetic text on a gradient.</p>' +
      "</main>"
  ),

  // A sandboxed frame cannot run axe, so it is reported as untested.
  "untested-frame": page(
    "Self-test untested frame",
    "<main><h1>Synthetic frame page</h1>" +
      '<iframe title="Synthetic sandboxed frame" sandbox="" srcdoc="&lt;p&gt;Synthetic framed text&lt;/p&gt;"></iframe>' +
      "</main>"
  ),

  // Low-contrast text that fades in after 3 s. Scanned too early it is
  // invisible (opacity 0) and passes, so only the settle wait makes it fail.
  "fade-in": page(
    "Self-test fade in",
    "<main><h1>Synthetic fade page</h1>" +
      '<p style="color:#777777;background-color:#888888;font-size:16px;animation:fade-in 600ms ease-in 3s both">Synthetic fading text.</p>' +
      "</main>",
    "<style>@keyframes fade-in{from{opacity:0}to{opacity:1}}</style>"
  ),

  // A finite animation that outlasts the settle limit, and a paused finite
  // animation: both keep the page from settling.
  "never-settles": page(
    "Self-test never settles",
    "<main><h1>Synthetic slow page</h1>" +
      '<p style="animation:fade-in 600s linear both">Synthetic slow text.</p>' +
      '<p style="animation:fade-in 600ms linear both paused">Synthetic paused text.</p>' +
      "</main>",
    "<style>@keyframes fade-in{from{opacity:0}to{opacity:1}}</style>"
  ),

  // A page that tries to reach other hosts with an image, a fetch, a
  // WebSocket and a second page it opens, and to register a service worker.
  // The self-test support must block and count the image, the fetch, the
  // second page's navigation and the WebSocket; with service workers blocked,
  // the registration requests nothing.
  "outbound-requests": page(
    "Self-test outbound requests",
    CLEAN_BODY.replace(
      "</main>",
      '<img src="https://outbound.invalid/pixel.png" alt="" width="1" height="1"></main>'
    ),
    '<script>fetch("https://outbound.invalid/beacon").catch(() => undefined);' +
      ' try { new WebSocket("wss://outbound.invalid/socket"); } catch (error) { void error; }' +
      ' window.open("https://outbound.invalid/second-page");' +
      ' navigator.serviceWorker?.register("/service-worker.js").catch(() => undefined);</script>'
  ),

  // Page script stops axe from installing, so the scanner itself errors.
  "scanner-error": page(
    "Self-test scanner error",
    "<main><h1>Synthetic scanner error page</h1></main>",
    '<script>Object.defineProperty(window, "axe", { value: Object.freeze({}), writable: false, configurable: false });</script>'
  ),

  // Page script makes the scanner throw an error whose name and message carry
  // page-controlled text, a URL and a selector; none of it may be reported.
  "hostile-scanner-error": page(
    "Self-test hostile scanner error",
    "<main><h1>Synthetic hostile scanner error page</h1></main>",
    "<script>Object.defineProperty(window, \"axe\", { configurable: false, get() {" +
      ' const error = new Error("CANARY-ERROR-9d2e https://canary.invalid/canary-url-6e0f #canary-id-91b2 <p>CANARY-TEXT-7f3a</p>");' +
      ' error.name = "CANARY-NAME-41aa"; throw error; } });</script>'
  ),

  // Page script makes individual axe rules throw. axe keeps scanning and
  // reports those rules as incomplete with an error; they did not run.
  "rule-error": page(
    "Self-test rule error",
    "<main><h1>Synthetic rule error page</h1><p>Synthetic text.</p></main>",
    "<script>Document.prototype.elementsFromPoint = function () {" +
      ' throw new Error("CANARY-ERROR-9d2e #canary-id-91b2 <p>CANARY-TEXT-7f3a</p>"); };</script>'
  ),
};
