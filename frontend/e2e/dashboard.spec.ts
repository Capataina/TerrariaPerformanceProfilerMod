import { expect, test } from '@playwright/test';
import fs from 'node:fs';
import path from 'node:path';

const SHOT_DIR = process.env.PP_SHOT_DIR ?? '';
const QUERY = process.env.PP_E2E_URL ? '' : '?mock=1';

test.describe('Performance Profiler Dashboard (Inline Multi-Open Drawers, Motion & All 4 Views)', () => {
  test('renders all 4 views + inline multi-open drawers across 1440px and 2560px in dark & light modes', async ({ page }) => {
    const errors: string[] = [];
    page.on('pageerror', (e) => errors.push(e.message));
    page.on('console', (m) => {
      if (m.type() === 'error') errors.push(m.text());
    });

    await page.setViewportSize({ width: 1440, height: 900 });
    await page.goto(`/${QUERY}`);
    await expect(page.getByText('Performance Profiler')).toBeVisible();
    await expect(page.getByTestId('recommendations-hero')).toBeVisible();
    await expect(page.getByTestId('session-timeline-chart')).toBeVisible();
    await expect(page.getByText('What You Should Do')).toBeVisible();

    const assertNoOverflow = async () => {
      const overflow = await page.evaluate(() => document.documentElement.scrollWidth > document.documentElement.clientWidth);
      expect(overflow).toBe(false);
    };
    await assertNoOverflow();

    if (SHOT_DIR) {
      fs.mkdirSync(SHOT_DIR, { recursive: true });
      await page.screenshot({ path: path.join(SHOT_DIR, '01-overview-dark-1440.png'), fullPage: true });
    }

    // Verify expanding & collapsing Biggest Lag Sources rows (including lower rows!) never gets blocked by Session History SVG
    // and never height-ratchets the left card permanently.
    const timelineBox = page.getByTestId('session-timeline-chart');
    const initialTimelineH = (await timelineBox.boundingBox())!.height;
    const topModBtns = page.locator('[data-testid^="overview-mod-"]');
    await topModBtns.nth(0).click();
    await topModBtns.nth(2).click();
    await topModBtns.nth(3).click();
    await expect(page.locator('[data-testid^="mod-inline-"]')).toHaveCount(3);
    await topModBtns.nth(0).click();
    await topModBtns.nth(2).click();
    await topModBtns.nth(3).click();
    await page.waitForTimeout(320);
    await expect(page.locator('[data-testid^="mod-inline-"]')).toHaveCount(0);
    const afterTimelineH = (await timelineBox.boundingBox())!.height;
    expect(Math.abs(afterTimelineH - initialTimelineH)).toBeLessThanOrEqual(4);

    // Clicking a red/amber freeze pin on Session History expands that freeze card below
    const firstPin = page.locator('[data-testid^="stall-pin-"]').first();
    if (await firstPin.isVisible()) {
      await firstPin.click();
      await expect(page.locator('[data-testid^="stall-inline-"]').first()).toBeVisible();
    }

    // Inline multi-open Freezes & Stutters on Overview (ensure 2 distinct rows open without re-toggling pin selection)
    const stallRows = page.locator('[data-testid^="stall-row-"]');
    if ((await stallRows.count()) >= 2) {
      if ((await stallRows.nth(0).getAttribute('aria-expanded')) !== 'true') await stallRows.nth(0).click();
      if ((await stallRows.nth(1).getAttribute('aria-expanded')) !== 'true') await stallRows.nth(1).click();
      await expect(page.locator('[data-testid^="stall-inline-"]')).toHaveCount(2);
    }

    // Switch Session Trend chart A -> B (FPS Timeline -> Memory & Churn)
    await page.getByTestId('chart-mode-memory').click();
    await expect(page.getByText('Managed Heap (MB)')).toBeVisible();
    await page.getByTestId('chart-mode-fps').click();

    // Inline Health & Overhead Governor drawer (open + close cleanly)
    await page.getByTestId('health-pill').click();
    await expect(page.getByTestId('health-inline-panel')).toBeVisible();
    await expect(page.getByText('Overhead Governor (Auto-Paused Hooks)')).toBeVisible();
    await page.waitForTimeout(260);
    if (SHOT_DIR) await page.screenshot({ path: path.join(SHOT_DIR, '02-health-inline-dark-1440.png') });
    await page.getByTestId('health-pill').click();
    await expect(page.getByTestId('health-inline-panel')).toHaveCount(0);

    // Inline Report Bug & Opt-Out Diagnostic Export drawer
    await page.getByTestId('report-bug-pill').click();
    await expect(page.getByTestId('report-bug-panel')).toBeVisible();
    await expect(page.getByTestId('diag-summary-box')).toContainText('Performance Profiler Bug Report Summary');
    if (!process.env.PP_E2E_URL) {
      await expect(page.getByTestId('diag-summary-box')).toContainText('macOS');
      await expect(page.getByTestId('diag-summary-box')).toContainText('CalamityMod');
    }
    await page.getByTestId('diag-opt-env').uncheck();
    await expect(page.getByTestId('diag-summary-box')).toContainText('System: [omitted by user]');
    await page.getByTestId('diag-opt-mods').uncheck();
    await expect(page.getByTestId('diag-summary-box')).toContainText('Mods: [omitted or no session]');
    if (!process.env.PP_E2E_URL) {
      await expect(page.getByTestId('diag-summary-box')).not.toContainText('CalamityMod');
    }
    await page.getByTestId('diag-opt-mods').check();
    await page.getByTestId('diag-opt-env').check();
    await page.getByTestId('diag-preview-toggle').click();
    await expect(page.getByTestId('diag-json-preview')).toContainText('"schemaVersion": 1');
    await page.getByTestId('report-bug-pill').click();
    await expect(page.getByTestId('report-bug-panel')).toHaveCount(0);

    // Mods tab + Mod Dependency Tree + Conflict Heatmap + multi-open inline drawers
    await page.getByTestId('nav-mods').click();
    await expect(page.getByPlaceholder('Search mods...')).toBeVisible();
    await expect(page.getByTestId('dependency-graph')).toBeVisible();
    if (!process.env.PP_E2E_URL) {
      // Verify 3-level transitive chain renders (CalamityVanities -> CalamityMod -> Luminance)
      await expect(page.locator('[data-testid="dep-node-CalamityVanities"][data-depth="0"]')).toBeVisible();
      await expect(page.locator('[data-testid="dep-node-CalamityMod"][data-depth="1"]').first()).toBeVisible();
      await expect(page.locator('[data-testid="dep-node-Luminance"][data-depth="2"]').first()).toBeVisible();
    }
    await expect(page.getByTestId('interaction-heatmap')).toBeVisible();
    await assertNoOverflow();

    const modRows = page.locator('[data-testid^="mod-row-"]');
    await modRows.nth(0).click();
    await modRows.nth(1).click();
    await modRows.nth(2).click();
    await expect(page.locator('[data-testid^="mod-inline-"]')).toHaveCount(3);
    await expect(page.getByTestId('collapse-all-mods')).toBeVisible();
    await page.waitForTimeout(260);
    if (SHOT_DIR) await page.screenshot({ path: path.join(SHOT_DIR, '03-mods-multi-open-dark-1440.png'), fullPage: true });

    // Close one while others stay open, then collapse all cleanly
    await modRows.nth(1).click();
    await expect(page.locator('[data-testid^="mod-inline-"]')).toHaveCount(2);
    await page.getByTestId('collapse-all-mods').click();
    await expect(page.locator('[data-testid^="mod-inline-"]')).toHaveCount(0);

    // Search focus & scroll stability under live 1 Hz polling
    const searchInput = page.getByPlaceholder('Search mods...');
    await searchInput.click();
    await searchInput.fill('Calamity');
    await page.waitForTimeout(1200);
    const stillFocused = await searchInput.evaluate((el) => document.activeElement === el);
    expect(stillFocused).toBe(true);
    await searchInput.fill('');

    // Insights tab
    await page.getByTestId('nav-insights').click();
    await expect(page.getByText(/Unused Mods You Can Remove|Everything looks clean/)).toBeVisible();
    await assertNoOverflow();
    if (SHOT_DIR) await page.screenshot({ path: path.join(SHOT_DIR, '04-insights-dark-1440.png'), fullPage: true });

    // Sessions tab + Modlist A/B Diff (animated open & close)
    await page.getByTestId('nav-sessions').click();
    await assertNoOverflow();
    const checks = page.locator('input[type="checkbox"]');
    if ((await checks.count()) >= 2) {
      await checks.nth(0).check();
      await checks.nth(1).check();
      await expect(page.getByTestId('modlist-diff')).toBeVisible();
    }
    if (SHOT_DIR) await page.screenshot({ path: path.join(SHOT_DIR, '05-sessions-dark-1440.png'), fullPage: true });

    // Light mode + 2560px ultrawide geometry check
    await page.getByTestId('theme-toggle').click();
    await page.getByTestId('nav-overview').click();
    await page.setViewportSize({ width: 2560, height: 1440 });
    await page.waitForTimeout(260);
    await assertNoOverflow();
    if (SHOT_DIR) await page.screenshot({ path: path.join(SHOT_DIR, '06-overview-light-2560.png'), fullPage: true });

    expect(errors).toEqual([]);
  });
});
