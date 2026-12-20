import { defineConfig, devices } from "@playwright/test";

// アクセシビリティの検査 (.github/workflows/a11y.yml)。ライト・ダーク・スマホの各プロジェクトで走る:
//   BASE_URL=<アプリの URL> bunx playwright test
export default defineConfig({
  testDir: "a11y",
  fullyParallel: true,
  // まれな揺れで落ちないよう、CI では 1 回だけやり直す (やり直して通ったものは flaky と表示される)
  retries: process.env.CI ? 1 : 0,
  reporter: process.env.CI ? [["github"], ["html", { open: "never" }]] : "list",
  use: {
    baseURL: process.env.BASE_URL ?? "http://127.0.0.1:8080",
    reducedMotion: "reduce",
  },
  expect: {
    // 縦に長いページは読み込みと安定待ちに時間がかかる
    timeout: 20_000,
  },
  projects: [
    {
      name: "desktop-light",
      use: { viewport: { width: 1280, height: 900 }, colorScheme: "light" },
    },
    {
      name: "desktop-dark",
      use: { viewport: { width: 1280, height: 900 }, colorScheme: "dark" },
    },
    // 画面の大きさだけスマホに合わせる (幅 412px)
    {
      name: "mobile",
      use: { ...devices["Pixel 7"], isMobile: false, deviceScaleFactor: 1 },
    },
  ],
});
