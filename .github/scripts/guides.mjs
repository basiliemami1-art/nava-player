// The guides of the website: one entry per page, in English and Persian.
// build-pages.mjs turns them into /guides/<slug>/ and /fa/guides/<slug>/. Button and menu names are the app's own.
// {{home}} and {{media}} become links relative to the page.

export const UPDATED = '2026-12-25';

export const GUIDES = [
  {
    slug: 'translate-subtitles-while-watching',
    image: { file: 'smart-subtitles.jpg', width: 1600, height: 907 },
    en: {
      nav: 'Translate subtitles while you watch',
      title: 'How to translate movie subtitles while you watch on Windows',
      description: 'Translate the subtitles of a film into 20 languages while it plays on Windows 10 or 11. Free, no API key, with .srt files, embedded tracks and online links.',
      alt: 'A film in Nava Player with the Spanish line on top and the English translation below it',
      intro: 'You have the film, but its subtitles are in a language you don’t read. Nava Player translates them line by line while the film plays, so you don’t have to upload a subtitle file to a website and download it again.',
      body: `
<h2>What you need</h2>
<ul>
  <li>A 64-bit PC with Windows 10 (1809 or later) or Windows 11, and an internet connection for the translation.</li>
  <li><a href="{{home}}#download">Nava Player</a>. It’s free and open source, and has no ads and no account.</li>
  <li>A film with subtitles: a file such as <code>.srt</code>, <code>.ass</code> or <code>.vtt</code>, or a text track inside the video.</li>
</ul>
<h2>Translate the subtitles</h2>
<ol>
  <li>Open the film in Nava. A subtitle file next to the video, or in a <code>Subs</code> folder, loads by itself. You can also drop one on the window.</li>
  <li>Open <strong>Settings</strong>, then <strong>Smart subtitles</strong>, and pick your language under <strong>Translate subtitles into</strong>.</li>
  <li>Back in the film, press <kbd>C</kbd> or the <strong>CC</strong> button. Press it again to turn the translation off.</li>
</ol>
<h2>Choose a translation engine</h2>
<p>The <strong>Subtitles</strong> panel of the player has three:</p>
<ul>
  <li><strong>Google Translate</strong> is free, needs no key and is very fast. It’s a machine translation, so jokes and idioms can come out flat.</li>
  <li><strong>Gemini</strong> uses the lines around each sentence and reads more naturally. It needs your own Gemini API key; Google’s limits apply.</li>
  <li><strong>Instant</strong> shows the Google version at once and replaces it with Gemini’s when that is ready.</li>
</ul>
<h2>Keep the translation</h2>
<p>Choose <strong>Save translated subtitles (SRT)</strong> in the same panel. The file works in other players too.</p>
<h2>If it doesn’t work</h2>
<ul>
  <li><strong>The film has no subtitles.</strong> Search for some with <kbd>Ctrl</kbd> <kbd>Shift</kbd> <kbd>F</kbd>, or press <kbd>Shift</kbd> <kbd>C</kbd> and let Nava write them from the speech. It listens on your PC, with a language pack of about 36 MB that is downloaded once.</li>
  <li><strong>The subtitle track is a picture.</strong> Tracks copied from Blu-ray (PGS) or DVD (VobSub) are images, not text. Look for a text version of the same subtitles.</li>
  <li><strong>The lines come too early or too late.</strong> Press <kbd>Z</kbd> or <kbd>X</kbd> to move them, or let Nava sync the subtitles to the audio.</li>
</ul>
<p>Only the subtitle text goes to the translation service, never the video. <a href="{{home}}#privacy">See what each online feature sends</a>.</p>`,
    },
    fa: {
      nav: 'ترجمهٔ زیرنویس هنگام تماشا',
      title: 'ترجمهٔ زیرنویس فیلم به فارسی هنگام پخش در ویندوز',
      description: 'زیرنویس انگلیسی یا هر زبان دیگر را هنگام پخش فیلم در ویندوز به فارسی ترجمه کنید. رایگان و بدون کلید، برای فایل srt، زیرنویس داخل فیلم و لینک آنلاین.',
      alt: 'پخش فیلم در نوا پلیر با متن اصلی در بالا و ترجمه در پایین',
      intro: 'فیلم را دارید ولی زیرنویس فارسی ندارد. نوا پلیر زیرنویس موجود را هنگام پخش، جمله به جمله ترجمه می‌کند. لازم نیست فایل زیرنویس را در سایتی بارگذاری و دوباره دانلود کنید.',
      body: `
<h2>چه چیزی لازم دارید؟</h2>
<ul>
  <li>رایانهٔ ۶۴ بیتی با ویندوز ۱۰ (نسخهٔ ۱۸۰۹ به بعد) یا ویندوز ۱۱، و اینترنت برای ترجمه.</li>
  <li><a href="{{home}}#download">نوا پلیر</a> که رایگان و متن‌باز است و تبلیغ و حساب کاربری ندارد.</li>
  <li>فیلمی با زیرنویس: فایلی مثل <code dir="ltr">.srt</code>، <code dir="ltr">.ass</code> یا <code dir="ltr">.vtt</code>، یا زیرنویس متنی داخل خود ویدیو.</li>
</ul>
<h2>ترجمهٔ زیرنویس، قدم به قدم</h2>
<ol>
  <li>فیلم را در نوا باز کنید. زیرنویسی که کنار ویدیو یا در پوشهٔ <code dir="ltr">Subs</code> باشد خودکار بارگذاری می‌شود. می‌توانید فایل زیرنویس را روی پنجره هم بکشید.</li>
  <li>در <strong>تنظیمات</strong>، بخش <strong>زیرنویس هوشمند</strong>، <strong>زبان ترجمه</strong> را روی فارسی بگذارید.</li>
  <li>به فیلم برگردید و کلید <kbd>C</kbd> یا دکمهٔ <strong>فا</strong> را بزنید. با همان کلید ترجمه خاموش می‌شود.</li>
</ol>
<h2>کدام موتور ترجمه را انتخاب کنم؟</h2>
<p>در پنل <strong>زیرنویس</strong> پخش‌کننده سه گزینه هست:</p>
<ul>
  <li><strong>Google Translate</strong> رایگان و بسیار سریع است و کلید نمی‌خواهد. چون ترجمه ماشینی است، شوخی‌ها و اصطلاح‌ها گاهی خوب درنمی‌آیند.</li>
  <li><strong>Gemini</strong> جمله‌های قبل و بعد را هم در نظر می‌گیرد و روان‌تر ترجمه می‌کند. کلید Gemini خودتان لازم است و محدودیت‌های گوگل را دارد.</li>
  <li><strong>نمایش فوری</strong> اول ترجمهٔ گوگل را نشان می‌دهد و وقتی ترجمهٔ Gemini آماده شد، آن را جایگزین می‌کند.</li>
</ul>
<h2>ذخیرهٔ زیرنویس فارسی</h2>
<p>در همان پنل <strong>ذخیرهٔ زیرنویس ترجمه‌شده (SRT)</strong> را بزنید. این فایل در پخش‌کننده‌های دیگر هم کار می‌کند.</p>
<h2>اگر ترجمه نشد</h2>
<ul>
  <li><strong>فیلم اصلاً زیرنویس ندارد:</strong> با <kbd>Ctrl</kbd> <kbd>Shift</kbd> <kbd>F</kbd> در اینترنت دنبال زیرنویس بگردید، یا با <kbd>Shift</kbd> <kbd>C</kbd> بگذارید نوا آن را از روی گفتار بسازد. نوا روی کامپیوتر خودتان گوش می‌دهد و فقط یک بار بستهٔ زبانی حدود ۳۶ مگابایت دریافت می‌کند.</li>
  <li><strong>زیرنویس از نوع تصویر است:</strong> زیرنویس‌های بلوری (PGS) و دی‌وی‌دی (VobSub) عکس‌اند، نه متن. نسخهٔ متنی همان زیرنویس را پیدا کنید.</li>
  <li><strong>زیرنویس جلو یا عقب است:</strong> با <kbd>Z</kbd> و <kbd>X</kbd> جابه‌جایش کنید، یا بگذارید نوا آن را با صدای فیلم هماهنگ کند.</li>
</ul>
<p>فقط متن زیرنویس به سرویس ترجمه فرستاده می‌شود، نه خود ویدیو. <a href="{{home}}#privacy">ببینید هر قابلیت آنلاین چه چیزی می‌فرستد</a>.</p>`,
    },
  },
  {
    slug: 'dual-subtitles-language-learning',
    image: { file: 'subtitle-tools.jpg', width: 1600, height: 907 },
    en: {
      nav: 'Learn a language with dual subtitles',
      title: 'Watch films with dual subtitles on Windows and learn a language',
      description: 'Show two subtitles at once on Windows: the original line and its translation. Click a word for its meaning, repeat a scene and save bilingual subtitles, free.',
      alt: 'The Subtitles panel of Nava Player next to a scene with Spanish and English subtitles',
      intro: 'With dual subtitles you read the original line and its translation together, so you can follow the story and still notice how a sentence is built. Nava Player makes the second line for you from any subtitle in text form.',
      body: `
<h2>Show two subtitles at once</h2>
<ol>
  <li>Open a film with subtitles in the language you’re learning.</li>
  <li>Press <kbd>C</kbd> to turn on the translation. Set your own language in <strong>Settings</strong>, <strong>Smart subtitles</strong>, <strong>Translate subtitles into</strong>.</li>
  <li>Open the <strong>Subtitles</strong> panel and turn on <strong>Bilingual subtitles</strong>. The original appears above the translation.</li>
</ol>
<h2>Click a word to see its meaning</h2>
<p>Press <kbd>W</kbd> for language-learning mode, then click a word in the original line. Nava explains it without leaving the film.</p>
<h2>Listen again</h2>
<ul>
  <li><kbd>J</kbd> goes back 10 seconds.</li>
  <li><kbd>B</kbd> repeats a part: press it at the start, then at the end.</li>
  <li><kbd>[</kbd> slows the film down and <kbd>]</kbd> speeds it up.</li>
  <li><kbd>Ctrl</kbd> <kbd>F</kbd> finds a line in the dialogue.</li>
</ul>
<h2>Keep both languages</h2>
<p><strong>Bilingual export</strong> in the Subtitles panel saves one file with both lines. It can also burn them into a copy of the video for a TV or phone.</p>
<h2>A routine that works well</h2>
<p>Watch a scene with both lines. Then turn the translation off with <kbd>C</kbd> and watch it again with the original only. Bring the translation back just for the sentences you missed.</p>`,
    },
    fa: {
      nav: 'یادگیری زبان با زیرنویس دوزبانه',
      title: 'پخش فیلم با زیرنویس دوزبانه در ویندوز برای یادگیری زبان',
      description: 'متن اصلی و ترجمهٔ فارسی را هم‌زمان زیر فیلم ببینید. روی هر واژه کلیک کنید تا معنی‌اش را ببینید، صحنه را تکرار کنید و زیرنویس دوزبانه را ذخیره کنید.',
      alt: 'پنل زیرنویس نوا پلیر در کنار صحنه‌ای با زیرنویس دوزبانه',
      intro: 'با زیرنویس دوزبانه جملهٔ اصلی و ترجمه‌اش را کنار هم می‌خوانید؛ هم داستان را دنبال می‌کنید و هم ساختار جمله را می‌بینید. نوا پلیر خط دوم را از روی هر زیرنویس متنی برایتان می‌سازد.',
      body: `
<h2>نمایش هم‌زمان دو زیرنویس</h2>
<ol>
  <li>فیلمی را باز کنید که زیرنویسش به زبانی است که یاد می‌گیرید، مثلاً انگلیسی.</li>
  <li>کلید <kbd>C</kbd> را بزنید تا ترجمه روشن شود. زبان خودتان را در <strong>تنظیمات</strong>، بخش <strong>زیرنویس هوشمند</strong>، <strong>زبان ترجمه</strong> انتخاب کنید.</li>
  <li>پنل <strong>زیرنویس</strong> را باز و <strong>نمایش دوزبانه</strong> را روشن کنید. متن اصلی بالای ترجمه می‌آید.</li>
</ol>
<h2>روی واژه کلیک کنید و معنی‌اش را ببینید</h2>
<p>با کلید <kbd>W</kbd> حالت یادگیری زبان را روشن کنید و روی یک واژه در متن اصلی بزنید. نوا همان‌جا، بدون خروج از فیلم، آن را توضیح می‌دهد.</p>
<h2>دوباره گوش کنید</h2>
<ul>
  <li><kbd>J</kbd> ده ثانیه به عقب می‌رود.</li>
  <li><kbd>B</kbd> یک بخش را تکرار می‌کند: یک بار در شروع و یک بار در پایان بخش بزنید.</li>
  <li><kbd>[</kbd> فیلم را کندتر و <kbd>]</kbd> تندتر می‌کند.</li>
  <li><kbd>Ctrl</kbd> <kbd>F</kbd> جمله‌ای را در گفت‌وگوها پیدا می‌کند.</li>
</ul>
<h2>ذخیرهٔ هر دو زبان</h2>
<p><strong>خروجی دوزبانه</strong> در پنل زیرنویس، هر دو خط را در یک فایل ذخیره می‌کند. می‌تواند آن‌ها را روی نسخه‌ای از ویدیو هم بچسباند تا در تلویزیون یا گوشی ببینید.</p>
<h2>یک روش ساده برای تمرین</h2>
<p>صحنه را با هر دو خط ببینید. بعد با <kbd>C</kbd> ترجمه را خاموش کنید و همان صحنه را فقط با متن اصلی ببینید. ترجمه را فقط برای جمله‌هایی که نفهمیدید برگردانید.</p>`,
    },
  },
  {
    slug: 'iptv-m3u-player-windows',
    image: { file: 'guide-240.jpg', width: 1680, height: 952 },
    en: {
      nav: 'Watch IPTV from an M3U playlist',
      title: 'How to play an IPTV M3U playlist or Xtream account on Windows',
      description: 'Add an M3U link, an M3U8 file or an Xtream login to a free, open-source IPTV player for Windows 10 and 11, with a TV guide (EPG), reminders and a quality setting.',
      alt: 'The TV guide of Nava Player with a sample playlist',
      caption: 'The TV guide with a sample playlist. The app is in Persian here; you can switch it to English in Settings.',
      intro: 'If your provider gave you an M3U link or a server address with a username and password, Nava Player can turn it into a channel list with a program guide. Use it with streams you’re allowed to watch; Nava doesn’t sell or include subscriptions.',
      body: `
<h2>Add your playlist or account</h2>
<ol>
  <li>Open <strong>TV</strong> and choose <strong>Add account</strong>.</li>
  <li>Choose the kind of details you have:
    <ul>
      <li><strong>Username and password (Xtream)</strong>: enter the server address, username and password. If you paste a full M3U link from an Xtream server, Nava fills in the three fields for you.</li>
      <li><strong>M3U link or file</strong>: paste the link, or choose an <code>.m3u</code> or <code>.m3u8</code> file.</li>
    </ul>
  </li>
  <li>For an Xtream account, <strong>Test connection</strong> checks the details. Then choose <strong>Add</strong>.</li>
</ol>
<p>The password is stored encrypted on your PC and is sent only to your provider’s server.</p>
<h2>Get the TV guide</h2>
<p>An Xtream account brings its own guide, and many M3U playlists contain a guide address. If yours doesn’t, paste an XMLTV link under <strong>Program guide</strong> when you add it. Press <kbd>G</kbd> to see all channels in a grid, and set a reminder for a program that hasn’t started.</p>
<h2>Set the picture quality</h2>
<p>Press <kbd>Q</kbd> on the TV page. <strong>Auto</strong> follows your connection, <strong>Highest quality</strong> stays at the top resolution, and a fixed resolution is there when you want to save data. The choice needs a channel that offers more than one resolution.</p>
<h2>If a channel doesn’t play</h2>
<ul>
  <li>Try another channel from the same list. If only one fails, the problem is usually at its source.</li>
  <li>If all of them fail, test the account again. It may have expired, or already be in use on as many devices as it allows.</li>
  <li>If playback keeps pausing, set the buffer to 20 seconds with <kbd>Q</kbd>.</li>
</ul>`,
    },
    fa: {
      nav: 'تماشای IPTV با فهرست M3U',
      title: 'پخش IPTV در ویندوز با لینک M3U یا حساب Xtream',
      description: 'لینک M3U، فایل M3U8 یا حساب Xtream را به پخش‌کنندهٔ رایگان و متن‌باز ویندوز ۱۰ و ۱۱ اضافه کنید؛ با جدول پخش (EPG)، یادآوری برنامه و انتخاب کیفیت.',
      alt: 'جدول پخش شبکه‌ها در نوا پلیر با فهرست نمونه',
      intro: 'اگر سرویس شما یک لینک M3U یا آدرس سرور با نام کاربری و رمز داده است، نوا پلیر آن را به فهرست شبکه‌ها با جدول پخش تبدیل می‌کند. از پخش‌هایی استفاده کنید که اجازهٔ تماشایشان را دارید؛ نوا اشتراک نمی‌فروشد و همراه برنامه هم اشتراکی نیست.',
      body: `
<h2>اضافه کردن فهرست یا حساب</h2>
<ol>
  <li><strong>تلویزیون</strong> را باز کنید و <strong>افزودن حساب</strong> را بزنید.</li>
  <li>نوع اطلاعاتی را که دارید انتخاب کنید:
    <ul>
      <li><strong>نام کاربری و رمز (Xtream)</strong>: آدرس سرور، نام کاربری و رمز را وارد کنید. اگر لینک کامل M3U یک سرور Xtream را بچسبانید، نوا هر سه خانه را خودش پر می‌کند.</li>
      <li><strong>لینک یا فایل M3U</strong>: لینک را بچسبانید یا فایل <code dir="ltr">.m3u</code> یا <code dir="ltr">.m3u8</code> را انتخاب کنید.</li>
    </ul>
  </li>
  <li>برای حساب Xtream با <strong>آزمایش اتصال</strong> اطلاعات را بررسی کنید و بعد <strong>افزودن</strong> را بزنید.</li>
</ol>
<p>رمز به‌صورت رمزگذاری‌شده روی رایانهٔ خودتان می‌ماند و فقط به سرور سرویس شما فرستاده می‌شود.</p>
<h2>جدول پخش شبکه‌ها</h2>
<p>حساب Xtream جدول پخش خودش را دارد و بسیاری از فهرست‌های M3U هم آدرس آن را در خود دارند. اگر فهرست شما ندارد، هنگام افزودن، لینک XMLTV را در <strong>راهنمای برنامه</strong> وارد کنید. با <kbd>G</kbd> جدول همهٔ شبکه‌ها را ببینید و برای برنامه‌ای که هنوز شروع نشده یادآوری بگذارید.</p>
<h2>انتخاب کیفیت تصویر</h2>
<p>در صفحهٔ تلویزیون <kbd>Q</kbd> را بزنید. حالت <strong>خودکار</strong> با سرعت اینترنت هماهنگ می‌شود، <strong>بالاترین کیفیت</strong> روی بیشترین وضوح می‌ماند و وضوح ثابت برای مصرف کمتر اینترنت است. این انتخاب برای شبکه‌هایی است که بیش از یک کیفیت دارند.</p>
<h2>اگر شبکه‌ای پخش نشد</h2>
<ul>
  <li>شبکهٔ دیگری از همان فهرست را امتحان کنید. اگر فقط یکی پخش نمی‌شود، مشکل معمولاً از منبع همان شبکه است.</li>
  <li>اگر هیچ‌کدام پخش نمی‌شود، حساب را دوباره آزمایش کنید. شاید اعتبارش تمام شده یا هم‌زمان روی بیشترین تعداد دستگاه مجاز باز است.</li>
  <li>اگر پخش مدام مکث می‌کند، با <kbd>Q</kbd> بافر را روی ۲۰ ثانیه بگذارید.</li>
</ul>`,
    },
  },
  {
    slug: 'video-upscaling-windows',
    updated: '2026-12-26',
    image: { file: 'before-after.jpg', width: 1280, height: 720 },
    en: {
      nav: 'Improve low-resolution video on Windows',
      title: 'How to upscale old videos on Windows without re-encoding',
      description: 'Compare the same frame before and after upscaling in Nava Player. Choose settings for old films, anime or live TV and fix stutter on a slower PC.',
      intro: 'A 360p clip can look soft on a large screen. Nava Player processes the picture as it plays, so you can try a different setting without editing the original file.',
      alt: 'A 360p scene with the original picture on the left and restoration enabled on the right',
      caption: 'The same frame on both sides. <a href="{{home}}#picture">Move the divider</a> to inspect the detail and the grain.',
      body: `
<h2>Test one change at a time</h2>
<ol>
  <li>Open the film and pause on a face, a sign or a patch of moving water. Use the same window size for both tests.</li>
  <li>In <strong>Picture</strong>, find <strong>Picture profile</strong>. Start on Auto. Check the active processing mode below the selector.</li>
  <li>Compare the edges of letters and the texture of skin. Bright outlines around letters suggest too much sharpening. If faces look waxy, ease off the noise reduction.</li>
  <li>Play a camera pan for 30 seconds. A setting that works on a still frame may drop frames in motion.</li>
</ol>
<h2>Pick a setting for your source</h2>
<ul>
  <li><strong>Old recordings:</strong> try reducing block edges before increasing sharpness. Test temporal denoise on moving subjects for trails.</li>
  <li><strong>Anime:</strong> compare Anime4K or ArtCNN on thin lines. Watch the outlines while the camera moves.</li>
  <li><strong>Live video:</strong> first check the stream resolution in the <a href="../iptv-m3u-player-windows/">IPTV quality menu</a>. Upscaling cannot recover detail absent from the source.</li>
</ul>
<h2>What if playback stutters?</h2>
<p>On compatible hardware try NVIDIA RTX Video or Intel VSR. Availability depends on the driver and decoder. On battery or at high frame rates, switch to Auto or Light and disable temporal denoise. If pauses happen only on live TV, test the connection and buffer before changing more filters.</p>`,
    },
    fa: {
      nav: 'بهبود کیفیت فیلم‌های کم‌وضوح در ویندوز',
      title: 'چطور کیفیت فیلم‌های قدیمی را هنگام پخش در ویندوز بهتر کنیم؟',
      description: 'تنظیم کیفیت تصویر در نوا پلیر برای فیلم قدیمی، انیمه و پخش زنده. تصویر قبل و بعد را مقایسه کنید و افت فریم را بدون تبدیل فایل کاهش دهید.',
      intro: 'اگر فیلم ۳۶۰p روی نمایشگر بزرگ تار به نظر می‌رسد، می‌توانید تصویر را هنگام تماشا بهبود دهید. نوا پلیر فایل اصلی را تغییر نمی‌دهد و لازم نیست منتظر تبدیل فیلم بمانید.',
      alt: 'یک قاب از فیلم ۳۶۰p با تصویر اصلی در سمت چپ و تصویر بهبود‌یافته در سمت راست',
      caption: 'هر دو سمت یک قاب را نشان می‌دهند. برای مقایسهٔ بافت و جزئیات، <a href="{{home}}#picture">مرز دو تصویر را حرکت دهید</a>.',
      body: `
<h2>هر بار یک تنظیم را عوض کنید</h2>
<ol>
  <li>فیلم را روی یک چهره، نوشته یا سطح آب نگه دارید. برای هر دو آزمایش اندازهٔ پنجره را ثابت نگه دارید.</li>
  <li>در بخش <strong>تصویر</strong>، <strong>پروفایل تصویر</strong> را روی حالت خودکار بگذارید. پایین فهرست ببینید کدام حالت فعال است.</li>
  <li>لبهٔ نوشته‌ها و بافت پوست را مقایسه کنید. هالهٔ روشن دور حروف می‌تواند نشانهٔ وضوح بیش‌ازحد باشد. اگر پوست مصنوعی به نظر می‌رسد، کاهش نویز را کمتر کنید.</li>
  <li>۳۰ ثانیه از صحنه‌ای را که دوربین حرکت می‌کند پخش کنید. ممکن است تنظیمی که روی تصویر ثابت خوب به نظر می‌رسد، هنگام حرکت باعث افت فریم شود.</li>
</ol>
<h2>چه تنظیمی برای چه فیلمی مناسب است؟</h2>
<ul>
  <li><strong>فیلم قدیمی</strong> — ابتدا اثر مربع‌های فشرده‌سازی را کم کنید، سپس وضوح را افزایش دهید. با روشن کردن کاهش نویز چندفریمی به رد حرکت سوژه دقت کنید.</li>
  <li><strong>انیمه</strong> — گزینه‌های Anime4K و ArtCNN را روی خطوط نازک امتحان کنید. هنگام حرکت دوربین ببینید کدام حالت لبه‌ها را بهتر حفظ می‌کند.</li>
  <li><strong>پخش زنده</strong> — اول <a href="../iptv-m3u-player-windows/">کیفیت خود کانال IPTV</a> را بررسی کنید. بزرگ‌نمایی نمی‌تواند همهٔ جزئیات ازدست‌رفتهٔ تصویر را بازگرداند.</li>
</ul>
<h2>اگر تصویر گیر کرد چه کنیم؟</h2>
<p>با کارت گرافیک سازگار، RTX Video یا Intel VSR را امتحان کنید. در دسترس بودن این گزینه‌ها به درایور و رمزگشا بستگی دارد. روی باتری یا در نرخ فریم بالا، حالت خودکار یا سبک را انتخاب و کاهش نویز چندفریمی را خاموش کنید. اگر فقط پخش زنده مکث دارد، ابتدا اتصال و بافر را بررسی کنید.</p>`,
    },
  },
];
