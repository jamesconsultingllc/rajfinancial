// ============================================================================
// Mail parsing packages: offline unit tests
// ============================================================================
// Synthetic messages only: no mailbox, network or credentials. Covers what the
// mailbox helper relies on, and the domutils override in package.json, which
// htmlparser2 was not released against.
// Run from tests/e2e: node --require ts-node/register --test unit/mail-parsing.test.ts
// ============================================================================

import { it } from "node:test";
import assert from "node:assert/strict";
import { simpleParser } from "mailparser";

const HTML_ONLY_MESSAGE = [
  "From: sender@example.test",
  "To: recipient@example.test",
  "Subject: Synthetic verification",
  "MIME-Version: 1.0",
  "Content-Type: text/html; charset=utf-8",
  "",
  "<html><body><table><tr><td>Your code is: <b>123456</b></td></tr></table></body></html>",
  "",
].join("\r\n");

it("reads a one-time code and its recipient from an HTML-only message", async () => {
  const parsed = await simpleParser(Buffer.from(HTML_ONLY_MESSAGE));

  assert.match(parsed.text ?? "", /Your code is: 123456/);
  assert.ok(!Array.isArray(parsed.to));
  assert.equal(parsed.to?.value[0]?.address, "recipient@example.test");
});

it("runs htmlparser2's domutils functions", () => {
  // Parsing a message only loads domutils; these call into it.
  const { DomUtils, parseDocument, parseFeed } = require("htmlparser2");

  assert.equal(DomUtils.textContent(parseDocument("<p>a<b>b</b></p>")), "ab");
  const feed = parseFeed("<rss><channel><title>Synthetic</title></channel></rss>");
  assert.equal(feed?.title, "Synthetic");
});

// GHSA-pggg-4f59-cwj6: @zone-eu/mailsplit up to 5.4.31 honoured a boundary
// parameter on a part that is not multipart, and cut the part at that line.
it("keeps a whole part that carries a boundary parameter but is not multipart", async () => {
  const message = [
    "To: recipient@example.test",
    "MIME-Version: 1.0",
    "Content-Type: multipart/mixed; boundary=OUTER",
    "",
    "--OUTER",
    "Content-Type: text/html; boundary=X",
    "",
    "<p>before the marker</p>",
    "--X",
    "<p>Your code is: 123456</p>",
    "--OUTER",
    'Content-Type: application/octet-stream; name="a.bin"; boundary=Y',
    'Content-Disposition: attachment; filename="a.bin"',
    "",
    "first half",
    "--Y",
    "second half",
    "--OUTER--",
    "",
  ].join("\r\n");

  const parsed = await simpleParser(Buffer.from(message));

  // The mailbox helper falls back to the HTML when there is no text.
  assert.match(parsed.html || "", /before the marker[\s\S]*Your code is: 123456/);
  assert.equal(parsed.attachments.length, 1);
  assert.equal(parsed.attachments[0]?.content.toString(), "first half\r\n--Y\r\nsecond half");
});
