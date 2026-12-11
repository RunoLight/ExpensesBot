// Points the published client at the API that Playwright starts (see playwright.config.ts).
import { readFileSync, writeFileSync } from "node:fs";

const file = ".client/wwwroot/appsettings.json";
const settings = JSON.parse(readFileSync(file, "utf8"));
settings.ApiBaseUrl = "http://localhost:5069/";
writeFileSync(file, JSON.stringify(settings, null, 2));
console.log(`ApiBaseUrl -> ${settings.ApiBaseUrl}`);
