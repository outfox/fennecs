const assert = require("node:assert/strict");
const { test } = require("node:test");
const { discordMessages } = require("./release-notes.cjs");

function plainText(content) {
    return { content, flags: 4, allowed_mentions: { parse: [] } };
}

test("plain text keeps links and disables previews and mentions", () => {
    const notes = "## Changes\nHello @everyone https://github.com/outfox";
    assert.deepEqual(discordMessages("0.8.0", notes), [plainText(`# New Version 0.8.0\n\n${notes}`)]);
});

test("split at section boundaries and include the version once", () => {
    const first = "a".repeat(1500);
    const second = "## More\n" + "b".repeat(1000);
    assert.deepEqual(discordMessages("v4.8.0.225-rc1", first + "\r\n\r\n" + second), [
        plainText("# New Version 4.8.0.225-rc1\n\n" + first),
        plainText(second),
    ]);
});

test("keep the entire note as text, even above the former attachment threshold", () => {
    const heading = "# New Version 0.8.0\n\n";
    for (const length of [2000, 2001, 6000]) {
        const notes = "x".repeat(length - heading.length);
        const parts = discordMessages("0.8.0", notes);
        assert.equal(parts.length, Math.ceil(length / 2000));
        assert.equal(parts.map(p => p.content).join(""), heading + notes);
        for (const part of parts) {
            assert.ok(part.content.length <= 2000);
            assert.deepEqual(part, plainText(part.content));
        }
    }
});

test("keep Unicode characters intact at a hard split", () => {
    const notes = "🦊".repeat(2100);
    const parts = discordMessages("0.8.0", notes);
    for (const { content } of parts) assert.ok(content.isWellFormed());
    assert.equal(parts.map(p => p.content).join(""), "# New Version 0.8.0\n\n" + notes);
});

test("each part of a long code sample has its own fences", () => {
    const code = "Console.WriteLine(123);\n".repeat(180);
    const parts = discordMessages("0.8.0", "x".repeat(1500) + "\n\n```cs\n" + code + "```");
    assert.equal(parts[0].content, "# New Version 0.8.0\n\n" + "x".repeat(1500));
    const lines = parts.slice(1).map(({ content }) => {
        assert.ok(content.length <= 2000);
        assert.match(content, /^```cs\n[\s\S]*\n```$/);
        return content.slice(6, -3);
    });
    assert.equal(lines.join(""), code);
});
