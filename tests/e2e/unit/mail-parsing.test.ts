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
