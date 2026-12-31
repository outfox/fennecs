const { execFileSync } = require("node:child_process");
const { setTimeout: delay } = require("node:timers/promises");

const SUPPRESS_EMBEDS = 1 << 2;
const LIMIT = 2000;

function discordMessages(tag, notes) {
    const heading = `# New Version ${tag.replace(/^v/, "")}`;
    let text = `${heading}\n\n${notes.trim().replace(/\r\n/g, "\n")}`;
    const messages = [];
    while (text.length > LIMIT) {
        // Keep sections together when possible. Fall back to paragraphs, lines and words.
        let end = ["\n## ", "\n\n", "\n", " "]
            .map(separator => text.lastIndexOf(separator, LIMIT))
            .find(index => index >= LIMIT / 2) ?? LIMIT;

        // Discord parses Markdown separately in each message.
        const fences = [...text.slice(0, end).matchAll(/^```[\w+.#-]{0,32} *$/gm)];
        let suffix = "", prefix = "";
        if (fences.length % 2) {
            const opening = fences.at(-1);
            if (opening.index > 0) {
                end = opening.index;
            } else {
                suffix = "\n```";
                prefix = opening[0].trimEnd() + "\n";
                const available = LIMIT - suffix.length;
                const lineEnd = text.lastIndexOf("\n", available);
                end = lineEnd > prefix.length ? lineEnd : available;
            }
        }
        if (/[\uD800-\uDBFF]/.test(text[end - 1])) end--;
        const part = text.slice(0, end).trimEnd();
        if (part) messages.push(part + suffix);
        text = prefix + text.slice(end).replace(/^\n+/, "");
    }
    if (text) messages.push(text);
    return messages.map(content => ({ content, flags: SUPPRESS_EMBEDS, allowed_mentions: { parse: [] } }));
}

async function post(webhook, tag, message) {
    const request = {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify(message),
        redirect: "error",
    };
    for (let attempt = 0; ; attempt++) {
        const response = await fetch(webhook, request);
        if (response.ok) return;
        if (response.status !== 429 || attempt >= 3) {
            throw new Error(`Discord rejected ${tag} (HTTP ${response.status})`);
        }
        const { retry_after } = await response.json();
        await delay(Math.ceil(retry_after * 1000));
    }
}

async function main() {
    const tags = new Set(process.env.TAGS?.match(/\S+/g));
    if (!tags.size) throw new Error("Provide at least one release tag");
    const webhook = new URL(process.env.DISCORD_WEBHOOK);
    webhook.searchParams.set("wait", "true");

    const messages = new Map();
    for (const tag of tags) {
        const release = execFileSync("gh", [
            "release", "view", "--repo", process.env.GITHUB_REPOSITORY, "--json", "body", "--", tag,
        ]);
        const { body } = JSON.parse(release);
        if (!body?.trim()) throw new Error(`${tag} has no release notes`);
        messages.set(tag, discordMessages(tag, body));
    }
    for (const [tag, parts] of messages) {
        console.log(`Posting ${tag}`);
        for (const part of parts) await post(webhook, tag, part);
    }
}

module.exports = { discordMessages };
if (require.main === module) {
    main().catch(error => {
        console.error(error.message);
        process.exitCode = 1;
    });
}
