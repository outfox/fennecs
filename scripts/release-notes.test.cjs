const assert = require("node:assert/strict");
const { test } = require("node:test");
const { discordMessage } = require("./release-notes.cjs");

test("short notes follow the fennecs version heading without pinging users", () => {
    const form = discordMessage("0.8.0", "## Changes\nHello @everyone https://github.com/outfox");
    assert.deepEqual(JSON.parse(form.get("payload_json")), {
        content: "# fennecs 0.8.0\n\n## Changes\nHello @everyone https://github.com/outfox",
        flags: 4,
        allowed_mentions: { parse: [] },
    });
});

test("long notes keep the heading and fit in one post", async () => {
    for (const length of [4096, 4097]) {
        const notes = "x".repeat(length);
        const form = discordMessage("v0.7.1-pre", notes);
        const { content, embeds, flags } = JSON.parse(form.get("payload_json"));
        assert.equal(content, "# fennecs 0.7.1-pre");
        assert.equal(flags, undefined);
        if (length === 4096) assert.deepEqual(embeds, [{ description: notes }]);
        else assert.equal(await form.get("files[0]").text(), notes);
    }
});
