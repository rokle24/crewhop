// Run against a local Pages build with Playwright and Chrome installed.
const assert = require("node:assert/strict");
const { chromium } = require("playwright");

async function check() {
    const base = new URL(process.argv[2]);
    assert.ok(["127.0.0.1", "localhost"].includes(base.hostname) && base.pathname.endsWith("/"));
    const browser = await chromium.launch({ channel: "chrome" });
    try {
        const page = await browser.newPage({ viewport: { width: 1366, height: 768 } });
        let release;
        const pending = new Promise(resolve => release = resolve);
        await page.route("https://fonts.googleapis.com/**", async route => {
            await pending;
            await route.fulfill({ contentType: "text/css", body: "" });
        });

        // Keep the external stylesheet pending while the user signs in.
        await page.goto(base.href, { waitUntil: "commit" });
        try {
            await page.locator("#password").fill("demo", { timeout: 10000 });
            await page.locator(".login-submit").click();
            await page.getByText("The Oak Room", { exact: true }).waitFor();
        } finally {
            release();
        }

        await page.waitForLoadState();
        await page.locator(".sidebar .logo").evaluate(image => image.decode());
        const resources = await page.evaluate(() => performance.getEntriesByType("resource")
            .map(entry => ({ path: new URL(entry.name).pathname, bytes: entry.encodedBodySize })));
        const logos = resources.filter(entry => entry.path.includes("/images/crewhop-logo"));
        assert.equal(logos.length, 1, "The dashboard should reuse the login logo");
        assert.ok(logos[0].bytes > 0 && logos[0].bytes < 250000, "Logo exceeds the desktop startup budget");
        assert.equal(resources.filter(entry => entry.path.endsWith("/dotnet.js")).length, 1);
    } finally {
        await browser.close();
    }
}

check().catch(error => {
    console.error(error);
    process.exitCode = 1;
});
