// The privacy policy of Nava Player, in English and Persian: /privacy/ and /fa/privacy/.
// The address is named in the Windows Package Manager manifest (PrivacyUrl), so it must not change.
// Checked against the source of both apps. Change `updated` whenever the text changes.

const REPO = 'https://github.com/basiliemami1-art/nava-player';
const ext = (url, text) => `<a href="${url}">${text}</a>`;
const table = (head, rows) => `<div class="policy-table"><table>
<thead><tr>${head.map((h) => `<th scope="col">${h}</th>`).join('')}</tr></thead>
<tbody>
${rows.map(([first, ...rest]) => `<tr><th scope="row">${first}</th>${rest.map((c) => `<td>${c}</td>`).join('')}</tr>`).join('\n')}
</tbody>
</table></div>`;

const GOOGLE = 'https://policies.google.com/privacy', MICROSOFT = 'https://privacy.microsoft.com/privacystatement', GITHUB = 'https://docs.github.com/site-policy/privacy-policies/github-general-privacy-statement';

export const PRIVACY = {
  paths: { en: 'privacy/', fa: 'fa/privacy/' },
  updated: '2027-01-01',
  image: { path: 'media/images/social.jpg', width: 1280, height: 640 },
  en: {
    nav: 'Privacy policy',
    title: 'Privacy policy of Nava Player',
    description: 'What Nava Player stores on your device, what leaves it and who receives it, for every online feature of the Windows and Android apps.',
    alt: 'Nava Player, a free video and music player',
    intro: 'Nava Player has no server of its own, no account, no ads and no usage statistics. The makers of Nava receive nothing from your device. Your films, songs and their subtitles are played on your device, and something is sent to another service only for a feature you use.',
    body: `
<p>This policy covers Nava Player for Windows, Nava for Android and this website.</p>
<h2 id="device">What stays on your device</h2>
<p>Nava keeps its data in its own folder and sends none of it to us:</p>
<ul>
  <li>settings, watch history and where you stopped, playlists, bookmarks, and the list of your media folders;</li>
  <li>posters, translated subtitles, lyrics and other files saved so they needn’t be fetched twice;</li>
  <li>addresses and sign-in details of TV lists and media servers you add, and API keys you enter;</li>
  <li>on Windows, a log for finding faults. It leaves out web addresses, file paths, keys and passwords.</li>
</ul>
<p>On Windows the folder is <code>%LOCALAPPDATA%\\NavaPlayer</code>. Settings, history, playlists, bookmarks, keys and sign-in details are encrypted there with Windows data protection for your user account. On Android the data is in the app’s private storage, API keys are encrypted with the phone’s key store, and the data is left out of backups.</p>
<h2 id="online">What is sent, and to whom</h2>
<p>On a new installation the welcome screen asks about translation, subtitle search and recognition of films; they are off until you turn them on. Each service also sees your IP address, as every website does, and handles what it receives under its own policy.</p>
${table(['When you use', 'What is sent', 'To whom'], [
  ['Subtitle translation', 'Subtitle text. With an AI engine also the title, a few neighbouring lines and your glossary', `Google Translate, or the service whose key you entered: Google Gemini, Groq or Cerebras`],
  ['Subtitles from the sound, on your PC', 'Nothing of the sound. The language pack is downloaded once', 'Hugging Face (the download)'],
  ['Subtitles from the sound, online', 'Short pieces of the film’s sound and its title, only with your own key', 'Groq or Google Gemini'],
  ['Voice-over', 'Translated subtitle lines', 'Microsoft’s online speech service'],
  ['Assistant (Windows)', 'Your questions, the title, your position and subtitles of the film. A still picture only when you ask about the scene', 'Google Gemini'],
  ['Word meanings', 'The word and its line', 'Google Translate or Google Gemini'],
  ['Recognition of films and series', 'The title and year read from the file name', 'TVmaze, IMDb, Wikidata, and TMDB with your key'],
  ['Subtitle search', 'The title, and a fingerprint and the size of the file (never the file)', 'OpenSubtitles and, on Windows, other subtitle sites such as SubDL and SubSource'],
  ['Lyrics search (Windows, off at first)', 'Artist and title of the song', 'LRCLIB'],
  ['Online videos, links, live TV and your media server', 'The requests needed to play them, with the sign-in you entered for that address', 'The site, channel or server you open'],
  ['YouTube page (Windows)', 'What youtube.com itself collects, as in a browser', 'Google. The page runs in Microsoft Edge WebView2'],
  ['SponsorBlock (Windows, off at first)', 'The first four characters of a hash of the video’s ID', 'sponsor.ajay.app'],
  ['Updates (Windows)', 'A request for the newest version of Nava when you press the button. Every few days a request for the newest version of yt-dlp, the tool that opens online videos; you can switch this off in Settings', 'GitHub'],
])}
<p>Nava never uploads your video files. With a free Gemini key, Google may use what it receives to improve its products; its ${ext('https://ai.google.dev/gemini-api/terms', 'terms for the Gemini API')} say how. Don’t use it for confidential material.</p>
<h2 id="remote">Phone remote</h2>
<p>The remote is off until you start it. It works inside your home network, and a phone needs the pairing code. Nothing passes through the internet or through us.</p>
<h2 id="reports">Problem reports</h2>
<p>Nava sends no crash reports by itself. <strong>Report a problem</strong> opens a form on GitHub in your browser with the version filled in. You see everything and decide whether to send it. Reports on GitHub are public, so leave out private addresses and passwords.</p>
<h2 id="delete">Your choices, and deleting your data</h2>
<ul>
  <li>Every online feature can be switched off in Settings. Nava then plays your own files without the internet.</li>
  <li>Watch history, saved translations, recognised titles and YouTube data can be cleared inside the Windows app.</li>
  <li>Removing Nava from Windows leaves your settings for a later installation. To delete them too, delete <code>%LOCALAPPDATA%\\NavaPlayer</code>. On Android, removing the app deletes its data.</li>
  <li>We hold no data about you, so there is nothing we could show, correct or delete. For data held by a service you used, ask that service.</li>
</ul>
<h2 id="website">This website</h2>
<p>The website sets no cookies and shows no ads. GitHub Pages delivers it, and GitHub logs visitors’ IP addresses for security. To show the newest versions, your browser asks GitHub for them. If the site counts visits, a line at the foot of the page says so and lets you opt out; it keeps totals only, without an address, an ID or a name.</p>
<h2 id="services">Policies of the services</h2>
<p>${[[GOOGLE, 'Google'], [MICROSOFT, 'Microsoft'], [GITHUB, 'GitHub'], ['https://groq.com/privacy-policy', 'Groq'], ['https://www.cerebras.ai/privacy-policy', 'Cerebras'], ['https://huggingface.co/privacy', 'Hugging Face'], ['https://www.themoviedb.org/privacy-policy', 'TMDB']].map(([u, n]) => ext(u, n)).join(', ')}.</p>
<h2 id="contact">Changes and contact</h2>
<p>When a feature changes what is sent, this page changes with it. ${ext(REPO + '/commits/main/.github/scripts/privacy.mjs', 'Every earlier version')} is public. Questions: ${ext(REPO + '/issues/new/choose', 'open an issue')}. For something that shouldn’t be public, use ${ext(REPO + '/security/advisories/new', 'the private form')}.</p>
`,
  },
  fa: {
    nav: 'حریم خصوصی',
    title: 'سیاست حریم خصوصی نوا پلیر',
    description: 'نوا پلیر چه چیزی را روی دستگاه شما نگه می‌دارد، چه چیزی از آن بیرون می‌رود و به دست چه کسی می‌رسد؛ برای همهٔ امکانات آنلاین ویندوز و اندروید.',
    alt: 'نوا پلیر، پخش‌کنندهٔ رایگان فیلم و آهنگ',
    intro: 'نوا پلیر سرور، حساب کاربری، تبلیغ و آمار استفاده ندارد و هیچ چیزی از دستگاه شما به دست سازندگانش نمی‌رسد. فیلم، آهنگ و زیرنویس روی دستگاه خودتان پخش می‌شود و فقط برای امکانی که از آن استفاده می‌کنید چیزی به سرویس دیگری فرستاده می‌شود.',
    body: `
<p>این متن دربارهٔ نوا پلیر برای ویندوز، نوا برای اندروید و همین سایت است.</p>
<h2 id="device">چه چیزی روی دستگاه شما می‌ماند</h2>
<p>نوا داده‌هایش را در پوشهٔ خودش نگه می‌دارد و هیچ‌کدام را برای ما نمی‌فرستد:</p>
<ul>
  <li>تنظیمات، تاریخچهٔ تماشا و جایی که فیلم را رها کرده‌اید، فهرست‌های پخش، نشانک‌ها و فهرست پوشه‌های رسانه؛</li>
  <li>پوسترها، زیرنویس‌های ترجمه‌شده، متن آهنگ‌ها و فایل‌های دیگری که ذخیره می‌شوند تا دوباره دریافت نشوند؛</li>
  <li>نشانی و مشخصات ورود فهرست‌های تلویزیون و سرورهای رسانه‌ای که اضافه می‌کنید، و کلیدهای API؛</li>
  <li>در ویندوز، یک گزارش برای پیدا کردن خطا که نشانی سایت‌ها، مسیر فایل‌ها، کلیدها و رمزها در آن نوشته نمی‌شود.</li>
</ul>
<p>این پوشه در ویندوز <code dir="ltr">%LOCALAPPDATA%\\NavaPlayer</code> است. تنظیمات، تاریخچه، فهرست‌های پخش، نشانک‌ها، کلیدها و مشخصات ورود آنجا با محافظت دادهٔ ویندوز برای حساب کاربری شما رمزگذاری می‌شوند. در اندروید داده‌ها در حافظهٔ خصوصی برنامه‌اند، کلیدهای API با مخزن کلید گوشی رمزگذاری می‌شوند و داده‌ها در نسخهٔ پشتیبان گوشی نمی‌آیند.</p>
<h2 id="online">چه چیزی و به کجا فرستاده می‌شود</h2>
<p>در نصب تازه، صفحهٔ خوش‌آمد دربارهٔ ترجمه، جستجوی زیرنویس و شناسایی فیلم می‌پرسد و تا روشنشان نکنید خاموش‌اند. هر سرویس مثل هر سایت دیگری نشانی IP شما را هم می‌بیند و با آنچه دریافت می‌کند طبق سیاست خودش رفتار می‌کند.</p>
${table(['وقتی استفاده می‌کنید از', 'چه چیزی فرستاده می‌شود', 'به کجا'], [
  ['ترجمهٔ زیرنویس', 'متن زیرنویس. با موتور هوش مصنوعی، عنوان، چند سطر پیش و پس و واژه‌نامهٔ شما هم', 'مترجم گوگل، یا سرویسی که کلیدش را داده‌اید: Google Gemini، Groq یا Cerebras'],
  ['زیرنویس از روی صدا، روی کامپیوتر خودتان', 'هیچ صدایی فرستاده نمی‌شود. بستهٔ زبان یک بار دریافت می‌شود', 'Hugging Face (برای دریافت بسته)'],
  ['زیرنویس از روی صدا، آنلاین', 'تکه‌های کوتاه صدای فیلم و عنوان آن، فقط با کلید خودتان', 'Groq یا Google Gemini'],
  ['خواندن ترجمه با صدا', 'سطرهای ترجمه‌شدهٔ زیرنویس', 'سرویس گفتار آنلاین مایکروسافت'],
  ['دستیار (ویندوز)', 'پرسش شما، عنوان، جای پخش و زیرنویس فیلم. تصویر صحنه فقط وقتی دربارهٔ آن بپرسید', 'Google Gemini'],
  ['معنی واژه‌ها', 'واژه و سطر آن', 'مترجم گوگل یا Google Gemini'],
  ['شناسایی فیلم و سریال', 'عنوان و سالی که از نام فایل خوانده می‌شود', 'TVmaze، IMDb، Wikidata و با کلید شما TMDB'],
  ['جستجوی زیرنویس', 'عنوان، و اثر انگشت و حجم فایل (نه خود فایل)', 'OpenSubtitles و در ویندوز سایت‌های زیرنویس دیگری مانند SubDL و SubSource'],
  ['جستجوی متن آهنگ (ویندوز، در آغاز خاموش)', 'نام خواننده و آهنگ', 'LRCLIB'],
  ['ویدیوی آنلاین، لینک، تلویزیون زنده و سرور رسانهٔ خودتان', 'درخواست‌های لازم برای پخش، با مشخصات ورودی که برای همان نشانی داده‌اید', 'سایت، شبکه یا سروری که باز می‌کنید'],
  ['صفحهٔ یوتیوب (ویندوز)', 'آنچه خود youtube.com مثل هر مرورگری جمع می‌کند', 'گوگل. این صفحه در Microsoft Edge WebView2 اجرا می‌شود'],
  ['SponsorBlock (ویندوز، در آغاز خاموش)', 'چهار نویسهٔ اول هشِ شناسهٔ ویدیو', 'sponsor.ajay.app'],
  ['به‌روزرسانی (ویندوز)', 'با زدن دکمه، درخواستی برای آخرین نسخهٔ نوا. هر چند روز هم درخواستی برای آخرین نسخهٔ yt-dlp، ابزاری که ویدیوهای آنلاین را باز می‌کند؛ این یکی در تنظیمات خاموش می‌شود', 'GitHub'],
])}
<p>نوا هیچ‌وقت فایل ویدیوی شما را جایی بارگذاری نمی‌کند. با کلید رایگان Gemini، گوگل می‌تواند از آنچه دریافت می‌کند برای بهتر کردن محصولاتش استفاده کند؛ جزئیات در ${ext('https://ai.google.dev/gemini-api/terms', 'شرایط Gemini API')} است. برای محتوای محرمانه از آن استفاده نکنید.</p>
<h2 id="remote">کنترل با گوشی</h2>
<p>کنترل با گوشی تا روشنش نکنید خاموش است. فقط در شبکهٔ خانگی شما کار می‌کند و گوشی به کد اتصال نیاز دارد. چیزی از اینترنت یا از ما نمی‌گذرد.</p>
<h2 id="reports">گزارش مشکل</h2>
<p>نوا خودش گزارش خطا نمی‌فرستد. «گزارش مشکل» یک فرم در گیت‌هاب را در مرورگر شما باز می‌کند که شمارهٔ نسخه در آن نوشته شده است. همه‌چیز را می‌بینید و خودتان دربارهٔ فرستادنش تصمیم می‌گیرید. گزارش‌های گیت‌هاب عمومی‌اند؛ نشانی خصوصی و رمز در آن‌ها ننویسید.</p>
<h2 id="delete">انتخاب‌های شما و پاک کردن داده‌ها</h2>
<ul>
  <li>هر امکان آنلاین در تنظیمات خاموش می‌شود. نوا بعد از آن فایل‌های خودتان را بدون اینترنت پخش می‌کند.</li>
  <li>تاریخچهٔ تماشا، ترجمه‌های ذخیره‌شده، عنوان‌های شناسایی‌شده و داده‌های یوتیوب از داخل برنامهٔ ویندوز پاک می‌شوند.</li>
  <li>حذف نوا از ویندوز تنظیمات شما را برای نصب بعدی نگه می‌دارد. برای پاک کردن آن‌ها پوشهٔ <code dir="ltr">%LOCALAPPDATA%\\NavaPlayer</code> را حذف کنید. در اندروید با حذف برنامه داده‌هایش هم پاک می‌شود.</li>
  <li>ما هیچ داده‌ای دربارهٔ شما نداریم که نشان دهیم، اصلاح کنیم یا پاک کنیم. برای داده‌ای که نزد سرویسی مانده است به همان سرویس مراجعه کنید.</li>
</ul>
<h2 id="website">همین سایت</h2>
<p>این سایت کوکی و تبلیغ ندارد. GitHub Pages آن را می‌فرستد و گیت‌هاب نشانی IP بازدیدکننده‌ها را برای امنیت ثبت می‌کند. مرورگر شما برای نشان دادن آخرین نسخه‌ها از گیت‌هاب می‌پرسد. اگر سایت بازدیدها را بشمارد، سطری در پایین صفحه این را می‌گوید و می‌توانید خاموشش کنید؛ فقط جمع کل نگه داشته می‌شود، بدون نشانی، شناسه یا نام.</p>
<h2 id="services">سیاست سرویس‌ها</h2>
<p>${[[GOOGLE, 'Google'], [MICROSOFT, 'Microsoft'], [GITHUB, 'GitHub'], ['https://groq.com/privacy-policy', 'Groq'], ['https://www.cerebras.ai/privacy-policy', 'Cerebras'], ['https://huggingface.co/privacy', 'Hugging Face'], ['https://www.themoviedb.org/privacy-policy', 'TMDB']].map(([u, n]) => ext(u, n)).join('، ')}.</p>
<h2 id="contact">تغییرها و تماس</h2>
<p>هر وقت امکانی چیز تازه‌ای بفرستد این صفحه هم عوض می‌شود و ${ext(REPO + '/commits/main/.github/scripts/privacy.mjs', 'همهٔ نسخه‌های قبلی')} عمومی است. پرسش‌ها را ${ext(REPO + '/issues/new/choose', 'در گیت‌هاب')} بنویسید. برای چیزی که نباید عمومی شود از ${ext(REPO + '/security/advisories/new', 'فرم خصوصی')} استفاده کنید.</p>
`,
  },
};
