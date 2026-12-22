import { defineConfig, devices } from "@playwright/test";

// Starts the API with the demo switched on and serves the published client (npm run publish-client),
// both on the ports the client's Development settings and the API's CORS list already expect.
export default defineConfig({
  testDir: "tests",
  timeout: 60_000,
  retries: process.env.CI ? 1 : 0,
  reporter: process.env.CI ? [["github"], ["html", { open: "never" }]] : "list",
  use: {
    baseURL: "http://localhost:5160",
    trace: "retain-on-failure",
    screenshot: "only-on-failure",
    // A browser already on the machine instead of Playwright's own download, if you point at one.
    launchOptions: process.env.CHROME_PATH ? { executablePath: process.env.CHROME_PATH } : {},
  },
  projects: [{ name: "phone", use: { ...devices["Pixel 7"] } }],
  webServer: [
    {
      command: "dotnet run --project ../ExpensesBot.Api -c Release --no-launch-profile",
      url: "http://localhost:5069/health",
      timeout: 180_000,
      reuseExistingServer: !process.env.CI,
      env: {
        ASPNETCORE_ENVIRONMENT: "Development",
        ASPNETCORE_URLS: "http://localhost:5069",
        Demo__Enabled: "true",
        // Every test is the same caller here, one app launch after another.
        RateLimiting__TokenLimit: "1000",
        ConnectionStrings__ExpensesDatabase: "Data Source=e2e/.data/expenses.db",
      },
    },
    {
      command: "npx serve .client/wwwroot -l 5160 -s",
      url: "http://localhost:5160",
      reuseExistingServer: !process.env.CI,
    },
  ],
});
