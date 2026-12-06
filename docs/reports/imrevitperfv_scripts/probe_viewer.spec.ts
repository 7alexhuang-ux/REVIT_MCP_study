import { test, expect, type Page } from "@playwright/test";
const glb = process.env.VIEWER_CPC_GLB ?? "";
const center = [-14.66, 4.8, 11.32];
async function open(page: Page, mode: string, distance: number) {
  const state = { mode, brightness: 0.32, exposure: 1.3, edgeAngle: 25, clipping: { enabled: false, bounds: [0, 1, 0, 1, 0, 1] }, camera: { position: [center[0] - distance, center[1], center[2]], target: center, up: [0, 1, 0] } };
  await page.route("**/models/*/views", (route) => route.fulfill({ json: { views: [{ id: "pv1", name: "沖孔板", source: "user", state }], canSave: false, canRevit: false, projectCode: "CPC", fileName: "cpc.glb" } }));
  await page.goto("/?model=cpc&view=pv1");
  await page.getByTestId("viewer-canvas").locator("canvas").first().waitFor({ timeout: 90_000 });
  await page.waitForTimeout(3500);
}
for (const [w, h] of [[1280, 800], [390, 844]]) {
  for (const mode of ["realistic", "shaded", "consistent"]) {
    test(`probe ${mode} ${w}x${h}`, async ({ page }) => {
      test.skip(!glb);
      await page.setViewportSize({ width: w, height: h });
      await open(page, mode, 3.2);
      const m = await page.evaluate(() => ({ sw: document.documentElement.scrollWidth, sh: document.documentElement.scrollHeight, cw: document.documentElement.clientWidth, ch: document.documentElement.clientHeight, bodySw: document.body.scrollWidth }));
      // 孔洞：板面中央區域亮度偏離中位數的像素占比
      const buf = await page.getByTestId("viewer-canvas").locator("canvas").first().screenshot();
      const ratio = await page.evaluate(async (b64) => {
        const img = new Image(); img.src = "data:image/png;base64," + b64; await img.decode();
        const c = document.createElement("canvas"); c.width = img.width; c.height = img.height; const ctx = c.getContext("2d")!; ctx.drawImage(img, 0, 0);
        const ww = Math.floor(img.width * 0.2), hh = Math.floor(img.height * 0.3); const x0 = Math.floor((img.width - ww) / 2), y0 = Math.floor((img.height - hh) / 2);
        const d = ctx.getImageData(x0, y0, ww, hh).data; const l: number[] = [];
        for (let i = 0; i < d.length; i += 4) l.push(0.299 * d[i] + 0.587 * d[i + 1] + 0.114 * d[i + 2]);
        const s = [...l].sort((a, b) => a - b); const med = s[Math.floor(s.length / 2)];
        return l.filter((v) => Math.abs(v - med) > 12).length / l.length;
      }, buf.toString("base64"));
      await page.screenshot({ path: `C:/Temp/imrevitperfv/shots/probe_${mode}_${w}x${h}.png` });
      console.log(`PROBE ${mode} ${w}x${h} scrollW=${m.sw} scrollH=${m.sh} clientW=${m.cw} clientH=${m.ch} bodySw=${m.bodySw} holeRatio=${ratio.toFixed(3)}`);
      expect(m.sw).toBeLessThanOrEqual(m.cw + 1);
    });
  }
}
