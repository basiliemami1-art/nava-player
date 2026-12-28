# Visits, clicks and downloads

A small, private report for the project's owner, in Persian. It keeps three things apart:

- **Clicks**: somebody pressed a download button on the website.
- **Downloads**: what GitHub counts for each file, Windows and Android apart, by version and processor. Updates and repeated downloads count too.
- **Installations**: nobody can count these, because Nava doesn't report them. The report never pretends otherwise.

**Today only the downloads work.** The website sends nothing until you set up a counter (below). Until then the report says that it has no data, not that there were no visits.

## گزارش فارسی روی رایانهٔ خودتان

فایل [refresh.cmd](refresh.cmd) را باز کنید. تعداد دانلودهای امروز از گیت‌هاب گرفته می‌شود و گزارش باز می‌شود. گیت‌هاب فقط جمع کل را می‌دهد، پس برای دیدن رشد هفتگی و ماهانه دست‌کم هفته‌ای یک بار این کار را بکنید. اگر GitHub CLI با حساب خودتان وارد شده باشد (`gh auth login`)، بازدید صفحهٔ گیت‌هاب هم ثبت می‌شود؛ خود گیت‌هاب آن را فقط ۱۴ روز نگه می‌دارد.

برای دیدن شمارنده در عمل، بدون اینترنت و بدون دست زدن به آمار واقعی، [preview.cmd](preview.cmd) را باز کنید.

داده‌ها و گزارش در پوشهٔ خانگی خودتان، در `.nava-insights/player`، می‌مانند. آن‌ها را منتشر نکنید.

## Commands

From the repository root, with Node 24 or newer. There is nothing to install.

| Command | What it does |
|---|---|
| `node tools/insights/insights.mjs snapshot` | Saves GitHub's totals of today and writes the report |
| `node tools/insights/insights.mjs pull` | Fetches the website's totals from your Worker and writes the report |
| `node tools/insights/insights.mjs report` | Writes the report from what is already saved |
| `node tools/insights/insights.mjs preview` | The site at `127.0.0.1:7482` with a test counter, and `/report` |
| `node --test tools/insights/insights.test.mjs` | Tests the rules, the Worker and the report on this computer |

A snapshot every Monday morning, if you want one (run this once in PowerShell, in this folder):

```powershell
Register-ScheduledTask 'Nava report' -Trigger (New-ScheduledTaskTrigger -Weekly -DaysOfWeek Monday -At 9am) -Action (New-ScheduledTaskAction -Execute node -Argument "`"$PWD\insights.mjs`" snapshot")
```

## Counting the website: a free Cloudflare Worker

This needs a Cloudflare account, so nobody can do it for you. The free plan is enough for a site of this size; [its limits](https://developers.cloudflare.com/workers/platform/pricing/) are on Cloudflare's own page.

1. Create an account at cloudflare.com, then in `tools/insights` run `npx wrangler login`.
2. `npx wrangler d1 create nava-insights`, and put the id it prints into [wrangler.toml](wrangler.toml).
3. `npx wrangler d1 execute nava-insights --remote --file schema.sql`
4. `npx wrangler secret put EXPORT_KEY`, and enter a long random password. It protects the totals.
5. `npx wrangler deploy`. It prints an address such as `https://nava-insights.example.workers.dev`.
6. On GitHub, under *Settings → Secrets and variables → Actions → Variables*, add `NAVA_STATS_URL` with that address and `/collect` at the end. Then run the *Website* workflow. From now on the site counts.
7. On your computer, write `~/.nava-insights/player/worker.json`: `{"url": "https://nava-insights.example.workers.dev", "key": "the password of step 4"}`. Never commit this file.

To stop, delete the variable and run *Website* again. If you'd rather use a server of your own, run `insights.mjs collect` there. It listens on `127.0.0.1:7483`; let your HTTPS proxy pass on only `POST /collect`, and turn off its request log for that path.

## What is stored

One row per day, page, language, source and event, with a number: for example *2026-12-28, android, fa, google, apk-arm64, 3*. Nothing else.

- **Never stored:** addresses (IP), browsers, screen sizes, full links, search words, names or IDs. There are no cookies. Like every web server, Cloudflare sees a visitor's address while it answers; the Worker neither reads nor logs it.
- **Visitors** are an estimate. The browser remembers the date of its last visit and says "my first page today", "this week" or "this month". Another browser or a private window counts again.
- **Conversion** is the share of page views with at least one click on a download.
- **Sources** are kinds of places, such as google, telegram or github. A link with `?utm_source=telegram` counts as Telegram. Without any hint it is *direct*.
- Visitors who send *Do Not Track* or *Global Privacy Control* aren't counted. Everyone else can switch counting off at the foot of the page.
- Anybody can send false counts to a public counter. Treat the numbers as a guide.

What people searched for is in [Search Console](https://search.google.com/search-console), not here.
