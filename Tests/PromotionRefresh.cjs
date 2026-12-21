// Run against a local portal with Playwright and Chrome installed:
// node Tests/PromotionRefresh.cjs http://127.0.0.1:3847/
const assert = require("node:assert/strict");
const { chromium } = require("playwright");

async function check() {
    const base = new URL(process.argv[2]);
    assert.ok(["127.0.0.1", "localhost"].includes(base.hostname) && base.pathname.endsWith("/"));
    const browser = await chromium.launch({ channel: "chrome" });
    try {
        const page = await browser.newPage();
        await page.goto(base.href);
        await page.locator("#email").fill("demo@crewhop.com");
        await page.locator("#password").fill("demo");
        await page.locator(".login-submit").click();
        await page.locator(".stat-card").first().waitFor();

        for (const [shortcut, venue] of [["create=1", "The Oak Room"], ["venue=venue-blue-harbor", "Blue Harbor Barber"]]) {
            const title = "Student offer " + shortcut;
            const card = page.locator(".promo-card").filter({ hasText: title });
            const link = new URL("promotions?" + shortcut + "&source=test#offers", base);
            await page.goto(link.href);
            await page.locator("#promo-title").fill(title);
            await page.locator("#promo-discount").fill("15%");
            await page.locator("form button[type=submit]").click();
            await card.getByText(venue + " · 15%", { exact: true }).waitFor();

            for (const label of ["20%", "30%"]) {
                await card.getByRole("button", { name: "Edit" }).click();
                await page.locator("#promo-discount").fill(label);
                await page.getByRole("button", { name: "Save changes" }).click();
                await card.getByText(venue + " · " + label, { exact: true }).waitFor();
            }

            await page.reload();
            await card.getByText(venue + " · 30%", { exact: true }).waitFor();
            assert.equal(await card.count(), 1);
            assert.equal(await page.locator("#promo-title").count(), 0, "Refresh reopened " + shortcut);
            assert.equal(new URL(page.url()).search, "?source=test");
            assert.equal(new URL(page.url()).hash, "#offers");

            await page.goto(link.href);
            await page.locator("form").getByRole("button", { name: "Cancel" }).click();
            await page.locator("#promo-title").waitFor({ state: "hidden" });
            await page.reload();
            await card.waitFor();
            assert.equal(await page.locator("#promo-title").count(), 0);
        }
    } finally {
        await browser.close();
    }
}

check().catch(error => {
    console.error(error);
    process.exitCode = 1;
});
