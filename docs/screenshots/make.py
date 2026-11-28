"""Re-takes the README's screenshots from the public demo.

Run the API with Demo:Enabled=true and the client locally, then:
    pip install playwright pillow && playwright install chromium
    python docs/screenshots/make.py http://localhost:5160 en
Writes one PNG per tab, the overview strip and the tour GIF next to this file.
"""
import asyncio
import pathlib
import sys

from PIL import Image
from playwright.async_api import async_playwright

BASE = sys.argv[1] if len(sys.argv) > 1 else "http://localhost:5160"
LANG = sys.argv[2] if len(sys.argv) > 2 else "en"
OUT = pathlib.Path(__file__).parent
NAMES = ["history", "accounts", "capital", "charts", "reports", "planning", "manage"]


async def shoot() -> list[pathlib.Path]:
    async with async_playwright() as p:
        browser = await p.chromium.launch()
        page = await (await browser.new_context(viewport={"width": 420, "height": 900}, device_scale_factor=2)).new_page()
        await page.goto(f"{BASE}/?demo={LANG}", wait_until="networkidle")
        await page.wait_for_timeout(4000)
        shots = [OUT / "home.png"]
        await page.screenshot(path=shots[0])

        tabs = page.locator(".tab-bar__tab")
        for i, name in enumerate(NAMES[: await tabs.count()]):
            await tabs.nth(i).click()
            await page.wait_for_timeout(1500)
            box = await page.locator(".tab-bar").first.bounding_box()
            await page.evaluate(f"window.scrollTo(0, {box['y']} + window.scrollY - 8)")
            await page.wait_for_timeout(400)
            shots.append(OUT / f"{name}.png")
            await page.screenshot(path=shots[-1])
        await browser.close()
        return shots


def finish(shots: list[pathlib.Path]) -> None:
    frames = []
    for shot in shots:
        image = Image.open(shot).convert("RGB").resize((420, 900), Image.LANCZOS)
        image.save(shot, optimize=True)
        frames.append(image.resize((360, 771), Image.LANCZOS).quantize(colors=128))

    picked = [Image.open(OUT / f"{n}.png") for n in ["home", "accounts", "capital", "reports", "planning"]]
    strip = Image.new("RGB", (sum(i.width for i in picked), 900), "white")
    for i, image in enumerate(picked):
        strip.paste(image, (i * 420, 0))
    strip.resize((1600, 686), Image.LANCZOS).save(OUT / "overview.png", optimize=True)
    frames[0].save(OUT / "tour.gif", save_all=True, append_images=frames[1:], duration=1800, loop=0, optimize=True)


finish(asyncio.run(shoot()))
