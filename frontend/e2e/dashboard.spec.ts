import { expect, test } from '@playwright/test';
import fs from 'node:fs';
import path from 'node:path';

const SHOT_DIR = process.env.PP_SHOT_DIR ?? '';
const QUERY = process.env.PP_E2E_URL ? '' : '?mock=1';

test.describe('Performance Profiler Dashboard (Reactiveness, Geometry & All 4 Views)', () => {
  test('renders all 4 views + 3 drawers cleanly across 1440px and 2560px in dark & light modes', async ({ page }) => {
    const errors: string[] = [];
    page.on('pageerror', (e) => errors.push(e.message));
    page.on('console', (m) => {
      if (m.type() === 'error') errors.push(m.text());
    });

    await page.setViewportSize({ width: 1440, height: 900 });
    await page.goto(`/${QUERY}`);
    await expect(page.getByText('Performance Profiler')).toBeVisible();
    await expect(page.getByText('Top Findings')).toBeVisible();

    // Check zero horizontal overflow on Overview
    const assertNoOverflow = async () => {
      const overflow = await page.evaluate(() => document.documentElement.scrollWidth > document.documentElement.clientWidth);
      expect(overflow).toBe(false);
    };
    await assertNoOverflow();

    if (SHOT_DIR) {
      fs.mkdirSync(SHOT_DIR, { recursive: true });
      await page.screenshot({ path: path.join(SHOT_DIR, '01-overview-dark-1440.png'), fullPage: true });
    }

    // Open Stall Forensics Drawer via recent stalls row
    const firstStall = page.locator('[data-testid^="stall-row-"]').first();
    if (await firstStall.isVisible()) {
      await firstStall.click();
      await expect(page.getByRole('dialog')).toBeVisible();
      await page.keyboard.press('Escape');
      await expect(page.getByRole('dialog')).toHaveCount(0);
    }

    // Open Health & Self-Cost Drawer via header pill
    await page.getByTestId('health-pill').click();
    await expect(page.getByText('Profiler Health & Memory Guard')).toBeVisible();
    await page.keyboard.press('Escape');

    // Mods tab + reactiveness: search focus & scroll stability under live 1s polling
    await page.getByTestId('nav-mods').click();
    await expect(page.getByPlaceholder('Search mods...')).toBeVisible();
    await assertNoOverflow();
    if (SHOT_DIR) await page.screenshot({ path: path.join(SHOT_DIR, '02-mods-dark-1440.png'), fullPage: true });

    const searchInput = page.getByPlaceholder('Search mods...');
    await searchInput.click();
    await searchInput.fill('Calamity');
    await page.waitForTimeout(1300); // wait across live 1 Hz poll boundary
    const stillFocused = await searchInput.evaluate((el) => document.activeElement === el);
    expect(stillFocused).toBe(true);
    await expect(searchInput).toHaveValue('Calamity');

    // Clear search, scroll table, open Mod Drawer -> assert 0px scroll drift across poll
    await searchInput.fill('');
    const scrollWrap = page.getByTestId('mods-table-scroll');
    await scrollWrap.evaluate((el) => { el.scrollTop = 180; });
    const beforeScroll = await scrollWrap.evaluate((el) => el.scrollTop);
    await page.locator('[data-testid^="mod-row-"]').nth(5).click();
    await expect(page.getByText('Update vs. Draw Split')).toBeVisible();
    await page.waitForTimeout(1200);
    const afterScroll = await scrollWrap.evaluate((el) => el.scrollTop);
    expect(Math.abs(afterScroll - beforeScroll)).toBeLessThanOrEqual(2);
    if (SHOT_DIR) await page.screenshot({ path: path.join(SHOT_DIR, '03-mod-drawer-dark-1440.png') });
    await page.keyboard.press('Escape');

    // Insights tab
    await page.getByTestId('nav-insights').click();
    await expect(page.getByText(/Unused Overhead|Everything looks clean/)).toBeVisible();
    await assertNoOverflow();
    if (SHOT_DIR) await page.screenshot({ path: path.join(SHOT_DIR, '04-insights-dark-1440.png'), fullPage: true });

    // Sessions tab + Modlist A/B Diff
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
    await assertNoOverflow();
    if (SHOT_DIR) await page.screenshot({ path: path.join(SHOT_DIR, '06-overview-light-2560.png'), fullPage: true });

    expect(errors).toEqual([]);
  });
});
