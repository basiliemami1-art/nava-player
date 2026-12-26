# Nava Player site counts

Run commands at the repository root with Node 24 or newer. No package installation, login or API key is needed for public downloads.

## گزارش خصوصی

در ویندوز فایل [refresh.cmd](refresh.cmd) را باز کنید تا تعداد دریافت‌های گیت‌هاب به‌روز شود و گزارش فارسی را ببینید. هر بار اجرا، جمع همان روز را به‌روز می‌کند. برای مقایسهٔ روزها، در روزهای مختلف گزارش بگیرید. برنامه خودش در پس‌زمینه اجرا نمی‌شود.

داده‌های واقعی در پوشهٔ `.nava-insights/player` در پوشهٔ خانگی حساب اجراکننده می‌مانند. اگر شمارنده روی سرور جداگانه اجرا می‌شود، گزارش سایت را همان‌جا بسازید. گزارش رایانهٔ شخصی مستقیماً به پایگاه دادهٔ سرور دسترسی ندارد.

برای پیش‌نمایش محلی، [preview.cmd](preview.cmd) را اجرا کنید و نشانی سایت یا آمار آزمایشی را که در پنجره می‌بینید باز کنید. با بستن پنجره پیش‌نمایش متوقف می‌شود. دکمه‌های دانلود به فایل‌های واقعی گیت‌هاب می‌رسند.

## Local test

1. Run `pwsh -File .github/scripts/build-site.ps1 -Out _site`.
2. Run `node tools/insights/insights.mjs preview`. Open [the Persian preview](http://127.0.0.1:7482/nava-player/fa/?utm_source=github) or [the English preview](http://127.0.0.1:7482/nava-player/). Reload [the local test report](http://127.0.0.1:7482/report) to inspect events. The preview overrides the configured counter URL. Download buttons still link to real releases.
3. Run `node tools/insights/insights.mjs preview-report` to export a test-only HTML report. Stop the preview with Ctrl+C. Test data lives in the ignored checkout directory `.nava-insights`.

## Live deployment, separate from preview

The static Pages build sends no counts unless configured. Keep the collector and its data **outside** the Pages artifact.

1. From a private checkout on a persistent host run `node tools/insights/insights.mjs collect` under an unprivileged service account with Node 24+. It listens on 127.0.0.1:7483 by default (override PORT if needed). Keep that account's home directory on persistent storage.
2. Reverse proxy only HTTPS POST /collect to the loopback listener. Preserve Origin, send Content-Length, limit request size and rate, disable request/access logs for that path, and review host log retention. The collector accepts the project's GitHub Pages origin. Update the exact origin in insights.mjs if moving to a custom domain. Browser-origin checks are not authentication. Automated or forged hits can distort public counters.
3. In the GitHub repository set the Actions **variable** `NAVA_STATS_URL` to your public HTTPS collector URL ending in /collect, without credentials, query or fragment. Rebuild Website after approval. The URL is public. Never put secrets there. Remove the variable and rebuild to disable counts.
4. On the collector host run `node tools/insights/insights.mjs snapshot` for the combined report or `node tools/insights/insights.mjs report` to regenerate it without fetching GitHub. Only the latest snapshot per UTC day is kept. The HTML is private and has no network dependencies. Do not publish the database or HTML. The report reads 30 days of web counts. Database rows are retained until the operator removes them.

## What gets counted

- Each visible page load counts once. Each event type counts once per load, including setup/ZIP clicks, the copy button, tour playback, subtitle controls, picture comparison and the link to the repository. A click is not a completed download. GitHub totals include repeated requests and updates. Neither metric counts unique people.
- The client sends only the page key, language, referral category and event name. The receiver adds the UTC date and increments a total. No cookies, fingerprint, visitor ID, raw referrer, page URL, query, free text or IP address is stored by this collector. Like any HTTP service, the host sees network addresses in transit.
- The footer toggle stores an opt-out preference locally. DNT and Global Privacy Control suppress events. The referral category is carried through same-tab navigation via session storage. Use utm_source=github, google, bing, telegram, youtube, aparat, virgool, reddit, instagram or alternativeto. Unknown tags become "other". A missing referrer can appear as direct.
- Check [Search Console](https://search.google.com/search-console) for search queries, impressions and indexing, and [GitHub Traffic](https://github.com/basiliemami1-art/nava-player/graphs/traffic) for repository visits. These private sources are separate from the local report.
