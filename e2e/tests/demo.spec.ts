import { expect, test, type Page, type Response } from "@playwright/test";

// The public demo (README's "Try the demo") must open with data, never with "Unauthorized":
// that is exactly how it broke once, with the demo switched off on the server.

/** API responses the page received, to check that none of them refused the demo. */
function watchApi(page: Page): Response[] {
  const responses: Response[] = [];
  page.on("response", (response) => {
    if (response.url().includes("/api/")) responses.push(response);
  });
  return responses;
}

for (const language of ["en", "ru"] as const) {
  test(`the ${language} demo opens with data and no sign-in errors`, async ({ page }) => {
    const api = watchApi(page);

    await page.goto(`/?demo=${language}`);

    await expect(page.locator(".demo-banner")).toBeVisible();
    await expect(page.locator(".summary-card__balance-amount")).toBeVisible({ timeout: 30_000 });
    await expect(page.locator(".transaction-row").first()).toBeVisible();
    await expect(page.locator(".error-message")).toHaveCount(0);
    await expect(page.locator(".sign-in-needed")).toHaveCount(0);

    const refused = api.filter((r) => r.status() === 401 || r.status() === 403);
    expect(refused.map((r) => `${r.status()} ${r.url()}`)).toEqual([]);
    expect(api.length).toBeGreaterThan(5);
  });
}

test("the demo is read-only: no buttons that would change something", async ({ page }) => {
  await page.goto("/?demo=en");
  await expect(page.locator(".transaction-row").first()).toBeVisible({ timeout: 30_000 });

  await expect(page.locator(".write-action:visible")).toHaveCount(0);
});

test("the demo has a family wallet to switch to", async ({ page }) => {
  await page.goto("/?demo=en");
  await page.getByRole("button", { name: /Family/ }).click();
  await expect(page.locator(".summary-card__balance-amount")).toBeVisible({ timeout: 30_000 });

  await page.getByRole("tab", { name: "Manage" }).click();
  await expect(page.getByText("Family").first()).toBeVisible();
});

test("Russian demo writes numbers the Russian way", async ({ page }) => {
  await page.goto("/?demo=ru");
  const balance = page.locator(".summary-card__balance-amount");
  await expect(balance).toBeVisible({ timeout: 30_000 });

  // "535 943,48 AMD": a no-break space between thousands and a decimal comma.
  await expect(balance).toHaveText(/\d,\d\d AMD/);
});
