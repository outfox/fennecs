const { execFileSync } = require("node:child_process");
const SUPPRESS_EMBEDS = 1 << 2;

function discordMessage(tag, notes) {
    const heading = `# fennecs ${tag.replace(/^v/, "")}`;
    const content = `${heading}\n\n${notes}`;
    const payload = { content: heading, allowed_mentions: { parse: [] } };
    const form = new FormData();
    if (content.length <= 2000) {
        payload.content = content;
        payload.flags = SUPPRESS_EMBEDS;
    } else if (notes.length <= 4096) {
        payload.embeds = [{ description: notes }];
    } else {
        form.append("files[0]", new Blob([notes], { type: "text/markdown" }), "release-notes.md");
    }
    form.set("payload_json", JSON.stringify(payload));
    return form;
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
        messages.set(tag, discordMessage(tag, body));
    }
    for (const [tag, body] of messages) {
        console.log(`Posting ${tag}`);
        const response = await fetch(webhook, { method: "POST", body, redirect: "error" });
        if (!response.ok) throw new Error(`Discord rejected ${tag} (HTTP ${response.status})`);
    }
}

module.exports = { discordMessage };
if (require.main === module) {
    main().catch(error => {
        console.error(error.message);
        process.exitCode = 1;
    });
}
