// The page of Nava for Android, in English and Persian: /android/ and /fa/android/.
// build-pages.mjs adds the head and the structured data, and fills in version, date, sizes and links (data-rel…).
// Names of buttons and settings are the app's own. Pictures: site/img/app/<lang>/phone-*.avif, taken from the app.

const REPO = 'https://github.com/basiliemami1-art/nava-player';
export const ANDROID = {
  paths: { en: 'android/', fa: 'fa/android/' },
  image: (lang) => ({ path: `img/android-${lang}.jpg`, width: 1200, height: 630 }),
  screenshots: ['phone-player.avif', 'phone-home-moon.avif', 'phone-library.avif', 'phone-tv.avif'],
  en: {
    name: 'Nava for Android',
    title: 'Nava Player for Android: media player with dual subtitles',
    ogTitle: 'Nava for Android: any film on your phone, in your language',
    description: 'Free, ad-free video player for Android: live subtitle translation, two subtitles at once, M3U live TV and real-time picture enhancement. APK for Android 8 or newer.',
    short: 'A free, open-source video player for Android that translates subtitles as you watch and shows two languages at once.',
    imageAlt: 'Nava on a phone, playing a film with the Persian translation above the English line',
    featureList: ['Live subtitle translation into 20 languages', 'Two subtitles at once', 'M3U live TV with an XMLTV guide', 'Real-time picture enhancement', 'Library for films, series and music', 'Interface in English and Persian'],
  },
  fa: {
    name: 'نوا برای اندروید',
    title: 'دانلود نوا پلیر برای اندروید | پلیر با زیرنویس فارسی و پخش IPTV',
    ogTitle: 'نوا برای اندروید: هر فیلمی روی گوشی، به زبان خودتان',
    description: 'پخش‌کنندهٔ ویدیوی رایگان و بدون تبلیغ برای اندروید: ترجمهٔ زیرنویس به فارسی هنگام پخش، دو زیرنویس با هم، پخش IPTV با فهرست M3U و افزایش کیفیت فیلم. دانلود مستقیم APK.',
    short: 'پخش‌کنندهٔ ویدیوی رایگان و متن‌باز برای اندروید که زیرنویس را هنگام تماشا ترجمه می‌کند و دو زبان را با هم نشان می‌دهد.',
    imageAlt: 'نوا روی گوشی، هنگام پخش فیلم با جملهٔ فارسی و انگلیسی زیر تصویر',
    featureList: ['ترجمهٔ زیرنویس هنگام پخش به ۲۰ زبان', 'نمایش دو زیرنویس با هم', 'تلویزیون زنده با فهرست M3U و راهنمای XMLTV', 'بهبود تصویر هنگام پخش', 'کتابخانهٔ فیلم، سریال و موسیقی', 'رابط فارسی و انگلیسی'],
  },
};

const T = {
  en: {
    home: 'Nava Player', skip: 'Skip to content', nav: 'Sections', navSubs: 'Subtitles', navPicture: 'Picture', navTv: 'Live TV', navFiles: 'Files', navInstall: 'Install', navFaq: 'FAQ', get: 'Download', other: 'فارسی', otherShort: 'فا',
    h1: 'Nava for Android', h1sub: 'Any film on your phone, in your language',
    lede: 'A free media player that translates subtitles while the film plays and keeps the original line under the translation. No ads and no account.',
    cta: 'Download the APK', facts: 'Version <span data-rel="android.version"></span>, <span data-rel="android.arm64.size"></span>, Android 8 or newer',
    ctaNote: 'This file is for ARM64, which nearly every phone sold since 2017 uses. <a href="#files">Which file do I need?</a>',
    heroAlt: 'Nava’s home page on a phone, lit by the film Moon Harbor', films: 'Films', filmNote: 'As in the app, the film you choose lights the page.', filmNames: { moon: 'Moon Harbor', lanterns: 'A Thousand Lanterns', aurora: 'Northern Light' },
    subsTitle: 'Two languages under one picture', subsAlt: 'A film on a phone held sideways. The Persian translation stands above the original English line.',
    subs: [
      ['Translated as you watch', 'Into 20 languages, a few lines ahead of the picture. Google Translate needs no key. With your own free Gemini key the lines read more naturally.'],
      ['Tap a word', 'Its meaning opens above the film, and the film waits for you.'],
      ['The whole script', 'Hold the phone upright and every line stands below the picture. Tap one to go there, search them all, or share both languages as a file.'],
      ['Subtitles from anywhere', 'From inside the video, from a file beside it, or from OpenSubtitles.'],
    ],
    subsNote: 'Nava can also read the translation aloud. That needs a text-to-speech voice for your language on the phone.',
    pictureTitle: 'Old films, clearer on the phone itself', compare: 'How much of the untouched picture shows', off: 'Off', on: 'On',
    pictureText: 'One frame of one 360p file, as Nava 1.2.0 shows it: enhancement off on the left, <strong>More detail</strong> on the right. It is our own film, scaled to 640 × 360 and compressed like a small web copy. Your films will look different.',
    looks: [
      ['Auto', 'follows the film’s quality, the phone’s power, its heat and its battery.'],
      ['Natural, Cinematic, More detail', 'clean and sharpen in different strengths. Skin keeps its colour.'],
      ['Live TV (IPTV), Old film', 'take away the blocks, noise and grain of broadcasts and worn copies.'],
      ['Anime, Clean lines, Maximum quality', 'run small neural networks (Anime4K and ArtCNN) when the film is small enough for your phone.'],
    ],
    pictureNote: 'Everything runs on the phone’s own graphics chip. No picture is uploaded, and it works without the internet. Hold the compare button in the player to see the original at any moment.',
    tvTitle: 'Live TV stays at the quality you choose', tvAlt: 'Live TV in Nava on a phone, with channels and what is on now',
    tvText: 'Open your own M3U or M3U8 list by address or from a file, with an XMLTV programme guide if you have one. Nava also offers lists of channels that their broadcasters made freely available.',
    tv: ['Choose <strong>Highest</strong>, <strong>Auto</strong> or one resolution, for a channel or for all of them. Nava remembers it.', 'On most channels a new quality joins at the edge of a segment, so the picture doesn’t stop for it.', 'If the connection drops, Nava comes back by itself.', 'Keep favourites, search channels and programmes, and see what comes next.'],
    tvNote: 'Nava sells no channels and includes no subscriptions.',
    galleryTitle: 'Your films, series and songs find their place',
    gallery: [['library', 'The library sorts films and series by their file names.'], ['film', 'A film’s page remembers where you stopped.'], ['music', 'Songs by album and artist, with their sound wave.'], ['picture', 'Enhancement, sound and subtitles are one tap from the film.']],
    filesTitle: 'Which file do I need?', filesIntro: 'Take ARM64. If Android then says “App not installed”, your phone is one of the few that need ARMv7.',
    version: 'Version', date: 'Released', needs: 'Needs', needsText: 'Android 8.0 or newer', news: 'What’s new',
    files: [['arm64', 'ARM64', 'Recommended', 'Nearly every phone and tablet sold since 2017. File name: arm64-v8a.'], ['armv7', 'ARMv7', '', 'Older 32-bit phones. File name: armeabi-v7a.'], ['x86_64', 'x86_64', '', 'Emulators and some Chromebooks.']],
    download: 'Download', copy: 'Copy', copied: 'Copied',
    cert: 'All versions carry one certificate. Its SHA-256 fingerprint:',
    installTitle: 'Install it in two minutes',
    install: ['Open this page on the phone and download the file above.', 'Tap the finished download. Android asks once whether your browser may install apps. Open <strong>Settings</strong>, allow it, and go back.', 'Tap <strong>Install</strong>, then <strong>Open</strong>.', 'Choose English or Persian, and decide whether Nava may translate and fetch posters. Both stay off until you say so.'],
    whyTitle: 'Why does Android show a warning?', why: 'Android shows one for every app from outside Google Play, and Nava isn’t there yet. Google Play Protect may offer to scan the file: let it. If you trust the file, continue under <strong>More details</strong>. Take Nava only from this page or from GitHub.',
    updateTitle: 'Updating', update: 'Download the newer file and open it. Your history, settings and lists stay.',
    helpTitle: 'If something doesn’t work',
    help: [
      ['“App not installed”', 'The file doesn’t fit the phone’s processor: try ARMv7. It can also mean too little free storage, or a copy of Nava signed by somebody else. Remove that copy first.'],
      ['Subtitle files beside my films don’t appear', 'Android hides them from apps. In Nava open <strong>Settings</strong>, then <strong>Subtitle files beside films</strong>, and allow access. Or open the subtitle file yourself from the subtitles panel.'],
      ['The translation doesn’t come', 'Check the internet, and that translation is allowed under <strong>Settings</strong>, <strong>Privacy</strong>. Subtitles that are pictures (Blu-ray PGS, DVD) can’t be translated.'],
      ['The picture stutters', 'Set <strong>Enhancement</strong> to <strong>Auto</strong> or <strong>Off</strong>, and <strong>Decoding</strong> to <strong>Hardware</strong>.'],
      ['A channel doesn’t open', 'Some stations aren’t on air all day or only play in some countries. Refresh the list, then try another channel. If all fail, the address of the list may have changed.'],
    ],
    helpMore: `Still stuck? <a href="${REPO}/issues/new/choose">Tell us</a> the phone’s model and its Android version. Please leave out private addresses and passwords of TV lists.`,
    privacyTitle: 'What leaves your phone', privacyIntro: 'Nava has no server and collects nothing. These things are sent only when you turn them on or ask for them:',
    when: 'When you use', what: 'What is sent, and to whom',
    privacy: [['Translation', 'Subtitle text, to Google Translate or Gemini'], ['Voice-over', 'The translated line, to Microsoft’s voice service'], ['Posters and ratings', 'The title, to TVmaze, IMDb or TMDB'], ['Subtitle search', 'The film’s name and a fingerprint of the file, to OpenSubtitles'], ['Word meanings', 'The word you tapped, to Google'], ['Live TV and links', 'A request to the list, channel or site you open']],
    permissions: 'Nava asks for your videos and songs, to build the library, and for notifications, to show the controls while playing. “All files access” is optional, for subtitle files beside your films.',
    faqTitle: 'Questions',
    faq: [
      ['Is Nava for Android free?', 'Yes. It’s free software under the GNU GPL 3.0, without ads, purchases or an account. The source code is on GitHub.'],
      ['Is it on Google Play?', 'Not yet. Download the APK here or from the project’s releases on GitHub.'],
      ['Does it work without the internet?', 'Your own films and songs do, and so does picture enhancement. Translation, posters, subtitle search and live TV need a connection.'],
      ['Does it play IPTV?', 'Yes: M3U and M3U8 lists with an XMLTV guide. Nava includes no paid channels, so bring your own list.'],
      ['Which phones was it tested on?', 'So far on Android’s emulator, as a phone, a foldable and a tablet, but not yet on real phones. If something is wrong on yours, please report the model.'],
      ['How is it different from Nava for Windows?', 'The Windows app also plays YouTube, writes subtitles from speech, has an assistant and can be controlled from a phone. The Android app has gestures, a floating window and sound in the background.'],
    ],
    pcTitle: 'And on your PC', pcText: 'Nava began on Windows. It translates the same way on a large screen, and adds YouTube, subtitles from speech and RTX or Intel upscaling.', pcLink: 'Nava for Windows', pcAlt: 'Nava’s home page on Windows, lit by the film Moon Harbor',
    source: 'Source code', changes: 'Changelog', issue: 'Report a problem', policy: 'Privacy policy', langHome: 'فارسی',
  },
  fa: {
    home: 'نوا پلیر', skip: 'رفتن به محتوا', nav: 'بخش‌ها', navSubs: 'زیرنویس', navPicture: 'تصویر', navTv: 'تلویزیون زنده', navFiles: 'فایل‌ها', navInstall: 'نصب', navFaq: 'پرسش‌ها', get: 'دانلود', other: 'English', otherShort: 'EN',
    h1: 'نوا برای اندروید', h1sub: 'هر فیلمی روی گوشی، به زبان خودتان',
    lede: 'پخش‌کنندهٔ رایگان ویدیو که زیرنویس را هنگام پخش به فارسی ترجمه می‌کند و جملهٔ اصلی را زیر ترجمه نگه می‌دارد. بدون تبلیغ و بدون حساب کاربری.',
    cta: 'دانلود APK', facts: 'نسخهٔ <span data-rel="android.version"></span>، <span data-rel="android.arm64.size"></span>، اندروید ۸ به بعد',
    ctaNote: 'این فایل برای پردازندهٔ ARM64 است که تقریباً همهٔ گوشی‌های فروخته‌شده از سال ۲۰۱۷ دارند. <a href="#files">کدام فایل مناسب گوشی من است؟</a>',
    heroAlt: 'صفحهٔ خانهٔ نوا روی گوشی، با نور فیلم بندر ماه', films: 'فیلم‌ها', filmNote: 'مثل خود برنامه، فیلمی که انتخاب می‌کنید صفحه را روشن می‌کند.', filmNames: { moon: 'بندر ماه', lanterns: 'هزار فانوس', aurora: 'نور شمالی' },
    subsTitle: 'دو زبان، زیر یک تصویر', subsAlt: 'فیلم روی گوشی خوابیده. ترجمهٔ فارسی بالای جملهٔ اصلی انگلیسی نشسته است.',
    subs: [
      ['ترجمه هنگام تماشا', 'به ۲۰ زبان و چند جمله جلوتر از تصویر. Google Translate کلید نمی‌خواهد. با کلید رایگان Gemini خودتان جمله‌ها روان‌تر می‌شوند.'],
      ['روی واژه بزنید', 'معنی‌اش بالای فیلم باز می‌شود و فیلم منتظر می‌ماند.'],
      ['متن کامل فیلم', 'گوشی را ایستاده بگیرید تا همهٔ جمله‌ها زیر تصویر بیایند. روی یکی بزنید تا فیلم به همان‌جا برود، میان آن‌ها جستجو کنید یا هر دو زبان را به شکل فایل بفرستید.'],
      ['زیرنویس از هر جا', 'از داخل خود ویدیو، از فایل کنار آن یا از OpenSubtitles.'],
    ],
    subsNote: 'نوا می‌تواند ترجمه را با صدا هم بخواند. برای این کار گوشی باید صدای گویندهٔ زبان شما را داشته باشد.',
    pictureTitle: 'فیلم قدیمی، واضح‌تر روی خود گوشی', compare: 'سهم تصویر دست‌نخورده', off: 'خاموش', on: 'روشن',
    pictureText: 'یک قاب از یک فایل ۳۶۰p، همان‌طور که نوا ۱٫۲٫۰ نشان می‌دهد: سمت چپ با بهبود تصویر خاموش و سمت راست با حالت <strong>جزئیات بیشتر</strong>. این فیلم کار خود ماست که به ۶۴۰ در ۳۶۰ کوچک و مثل نسخه‌های کم‌حجم اینترنتی فشرده شده است. نتیجه برای فیلم شما فرق می‌کند.',
    looks: [
      ['خودکار', 'با کیفیت فیلم، توان گوشی، دما و باتری هماهنگ می‌شود.'],
      ['طبیعی، سینمایی، جزئیات بیشتر', 'با شدت‌های متفاوت تصویر را تمیز و واضح می‌کنند. رنگ پوست طبیعی می‌ماند.'],
      ['شبکه‌های تلویزیونی، احیای فیلم قدیمی', 'بلوک، نویز و دانهٔ پخش تلویزیونی و نسخه‌های فرسوده را کم می‌کنند.'],
      ['انیمه، خطوط تمیز، بیشترین کیفیت', 'وقتی اندازهٔ فیلم به توان گوشی بخورد، شبکه‌های عصبی کوچک (Anime4K و ArtCNN) را اجرا می‌کنند.'],
    ],
    pictureNote: 'همه‌چیز روی تراشهٔ گرافیکی خود گوشی انجام می‌شود. هیچ تصویری فرستاده نمی‌شود و اینترنت هم لازم نیست. دکمهٔ مقایسه را در پخش‌کننده نگه دارید تا هر لحظه تصویر اصلی را ببینید.',
    tvTitle: 'تلویزیون زنده، با همان کیفیتی که خواسته‌اید', tvAlt: 'تلویزیون زندهٔ نوا روی گوشی، با شبکه‌ها و برنامهٔ در حال پخش',
    tvText: 'فهرست M3U یا M3U8 خودتان را با نشانی یا از فایل باز کنید و اگر دارید، راهنمای برنامه‌ها (XMLTV) را هم بدهید. نوا فهرست شبکه‌هایی را هم دارد که خود پخش‌کننده‌ها آزاد گذاشته‌اند.',
    tv: ['<strong>بالاترین</strong>، <strong>خودکار</strong> یا یک وضوح مشخص را برای یک شبکه یا همهٔ شبکه‌ها انتخاب کنید. نوا آن را به یاد می‌سپارد.', 'در بیشتر شبکه‌ها کیفیت تازه روی مرز قطعه‌ها وصل می‌شود، پس تصویر برای آن نمی‌ایستد.', 'اگر ارتباط قطع شود، نوا خودش دوباره وصل می‌شود.', 'شبکه‌های دلخواه را نگه دارید، میان شبکه‌ها و برنامه‌ها جستجو کنید و ببینید بعدش چه پخش می‌شود.'],
    tvNote: 'نوا شبکه نمی‌فروشد و هیچ اشتراکی همراه ندارد.',
    galleryTitle: 'فیلم‌ها، سریال‌ها و آهنگ‌ها جای خودشان را پیدا می‌کنند',
    gallery: [['library', 'کتابخانه فیلم‌ها و سریال‌ها را از روی نام فایل مرتب می‌کند.'], ['film', 'صفحهٔ هر فیلم یادش می‌ماند کجا مانده‌اید.'], ['music', 'آهنگ‌ها بر اساس آلبوم و خواننده، با موج صدا.'], ['picture', 'بهبود تصویر، صدا و زیرنویس فقط یک ضربه با فیلم فاصله دارند.']],
    filesTitle: 'کدام فایل مناسب گوشی من است؟', filesIntro: 'ARM64 را بگیرید. اگر اندروید گفت «برنامه نصب نشد»، گوشی شما از معدود گوشی‌هایی است که ARMv7 می‌خواهد.',
    version: 'نسخه', date: 'تاریخ انتشار', needs: 'سیستم لازم', needsText: 'اندروید ۸٫۰ به بعد', news: 'تازه‌های این نسخه',
    files: [['arm64', 'ARM64', 'پیشنهاد ما', 'تقریباً همهٔ گوشی‌ها و تبلت‌های فروخته‌شده از سال ۲۰۱۷. در نام فایل: arm64-v8a.'], ['armv7', 'ARMv7', '', 'گوشی‌های قدیمی ۳۲ بیتی. در نام فایل: armeabi-v7a.'], ['x86_64', 'x86_64', '', 'شبیه‌سازها و بعضی کروم‌بوک‌ها.']],
    download: 'دانلود', copy: 'کپی', copied: 'کپی شد',
    cert: 'همهٔ نسخه‌ها یک گواهی دارند. اثر انگشت SHA-256 آن:',
    installTitle: 'نصب در دو دقیقه',
    install: ['این صفحه را روی گوشی باز کنید و فایل بالا را دانلود کنید.', 'روی فایل دانلودشده بزنید. اندروید یک بار می‌پرسد که مرورگر اجازهٔ نصب برنامه دارد یا نه. <strong>تنظیمات</strong> را باز کنید، اجازه بدهید و برگردید.', '<strong>نصب</strong> و بعد <strong>باز کردن</strong> را بزنید.', 'فارسی یا انگلیسی را انتخاب کنید و بگویید نوا اجازهٔ ترجمه و گرفتن پوستر دارد یا نه. تا نخواهید، هر دو خاموش می‌مانند.'],
    whyTitle: 'چرا اندروید هشدار می‌دهد؟', why: 'اندروید این هشدار را برای هر برنامه‌ای می‌دهد که از بیرون Google Play آمده باشد و نوا هنوز آنجا نیست. شاید Google Play Protect بخواهد فایل را بررسی کند؛ بگذارید این کار را بکند. اگر به فایل اطمینان دارید، از <strong>جزئیات بیشتر</strong> ادامه دهید. نوا را فقط از همین صفحه یا از گیت‌هاب بگیرید.',
    updateTitle: 'به‌روزرسانی', update: 'فایل تازه را دانلود و باز کنید. تاریخچه، تنظیمات و فهرست‌هایتان می‌مانند.',
    helpTitle: 'اگر چیزی کار نکرد',
    help: [
      ['«برنامه نصب نشد»', 'فایل با پردازندهٔ گوشی جور نیست؛ ARMv7 را امتحان کنید. شاید هم حافظهٔ گوشی پر است یا نسخه‌ای از نوا با امضای کس دیگری روی گوشی هست که اول باید آن را پاک کنید.'],
      ['زیرنویس‌های کنار فیلم پیدا نمی‌شوند', 'اندروید این فایل‌ها را از برنامه‌ها پنهان می‌کند. در نوا <strong>تنظیمات</strong> و سپس <strong>زیرنویس‌های کنار فیلم</strong> را باز کنید و اجازه بدهید، یا فایل زیرنویس را خودتان از پنل زیرنویس باز کنید.'],
      ['ترجمه نمی‌آید', 'اینترنت را بررسی کنید و ببینید در <strong>تنظیمات</strong>، بخش <strong>حریم خصوصی</strong>، ترجمه مجاز است. زیرنویس‌های تصویری (PGS بلوری و DVD) را نمی‌شود ترجمه کرد.'],
      ['تصویر گیر می‌کند', '<strong>بهبود تصویر</strong> را روی <strong>خودکار</strong> یا <strong>خاموش</strong> و <strong>رمزگشایی</strong> را روی <strong>سخت‌افزاری</strong> بگذارید.'],
      ['شبکه‌ای باز نمی‌شود', 'بعضی شبکه‌ها شبانه‌روزی نیستند یا فقط در بعضی کشورها پخش می‌شوند. فهرست را تازه کنید و شبکهٔ دیگری را امتحان کنید. اگر هیچ‌کدام باز نشد، شاید نشانی فهرست عوض شده باشد.'],
    ],
    helpMore: `هنوز حل نشده؟ مدل گوشی و نسخهٔ اندرویدش را <a href="${REPO}/issues/new/choose">به ما بگویید</a>. لطفاً نشانی خصوصی و رمز فهرست‌های تلویزیون را ننویسید.`,
    privacyTitle: 'چه چیزی از گوشی بیرون می‌رود', privacyIntro: 'نوا سروری ندارد و چیزی جمع نمی‌کند. این‌ها فقط وقتی فرستاده می‌شوند که خودتان روشنشان کنید یا بخواهید:',
    when: 'وقتی استفاده می‌کنید از', what: 'چه چیزی و برای چه کسی فرستاده می‌شود',
    privacy: [['ترجمه', 'متن زیرنویس، به Google Translate یا Gemini'], ['دوبلهٔ هم‌زمان', 'جملهٔ ترجمه‌شده، به سرویس گفتار مایکروسافت'], ['پوستر و امتیاز', 'نام فیلم، به TVmaze، IMDb یا TMDB'], ['جستجوی زیرنویس', 'نام فیلم و اثر انگشت فایل، به OpenSubtitles'], ['معنی واژه', 'واژه‌ای که روی آن زده‌اید، به گوگل'], ['تلویزیون زنده و لینک', 'درخواستی به همان فهرست، شبکه یا سایتی که باز می‌کنید']],
    permissions: 'نوا برای ساختن کتابخانه اجازهٔ دیدن ویدیوها و آهنگ‌ها را می‌خواهد و برای نشان دادن دکمه‌ها هنگام پخش، اجازهٔ اعلان. «دسترسی به همهٔ فایل‌ها» اختیاری است و فقط برای زیرنویس‌های کنار فیلم‌هاست.',
    faqTitle: 'پرسش‌ها',
    faq: [
      ['نوا برای اندروید رایگان است؟', 'بله. نرم‌افزار آزاد با مجوز GNU GPL 3.0 است، بدون تبلیغ، خرید درون‌برنامه‌ای یا حساب کاربری. کد منبع آن در گیت‌هاب است.'],
      ['در Google Play هست؟', 'هنوز نه. فایل APK را از همین صفحه یا از بخش نسخه‌های پروژه در گیت‌هاب بگیرید.'],
      ['بدون اینترنت کار می‌کند؟', 'فیلم‌ها و آهنگ‌های خودتان و بهبود تصویر بدون اینترنت کار می‌کنند. ترجمه، پوستر، جستجوی زیرنویس و تلویزیون زنده اینترنت می‌خواهند.'],
      ['IPTV پخش می‌کند؟', 'بله، فهرست M3U و M3U8 با راهنمای XMLTV. نوا هیچ شبکهٔ پولی همراه ندارد و فهرست را خودتان باید داشته باشید.'],
      ['روی چه گوشی‌هایی آزمایش شده؟', 'تا امروز روی شبیه‌ساز اندروید، در اندازهٔ گوشی، تاشو و تبلت، و هنوز نه روی گوشی واقعی. اگر روی گوشی شما مشکلی بود، لطفاً مدلش را گزارش کنید.'],
      ['با نسخهٔ ویندوز چه فرقی دارد؟', 'نسخهٔ ویندوز یوتیوب هم پخش می‌کند، از روی گفتار زیرنویس می‌سازد، دستیار دارد و با گوشی کنترل می‌شود. نسخهٔ اندروید حرکت‌های انگشت، پنجرهٔ شناور و پخش صدا در پس‌زمینه دارد.'],
    ],
    pcTitle: 'و روی رایانه', pcText: 'نوا از ویندوز شروع شد. آنجا هم زیرنویس را به همین شکل ترجمه می‌کند و یوتیوب، ساخت زیرنویس از روی گفتار و افزایش وضوح با RTX یا Intel را هم دارد.', pcLink: 'نوا برای ویندوز', pcAlt: 'صفحهٔ خانهٔ نوا روی ویندوز، با نور فیلم بندر ماه',
    source: 'کد منبع', changes: 'فهرست تغییرات', issue: 'گزارش مشکل', policy: 'سیاست حریم خصوصی', langHome: 'English',
  },
};

const FINGERPRINT = 'AF:F6:DB:5D:DB:31:BF:02:E4:92:6A:48:FC:02:30:66 D3:6D:F8:67:51:2F:D0:74:D2:64:BE:FF:19:67:4C:08';
const PHONE = '<svg viewBox="0 0 24 24" width="30" height="30" aria-hidden="true"><path fill="currentColor" fill-rule="evenodd" d="M8 1.500h8A2.500 2.500 0 0 1 18.500 4v16a2.500 2.500 0 0 1-2.500 2.500H8A2.500 2.500 0 0 1 5.500 20V4A2.500 2.500 0 0 1 8 1.500zm2.300 7v7l5.400-3.500zM10 18.900h4v1.100h-4z"/></svg>';

export function androidPage(lang) {
  const t = T[lang], fa = lang === 'fa', other = fa ? 'en' : 'fa', root = fa ? '../../' : '../', home = '../';
  const app = `${root}img/app/${lang}/`;
  const shot = (name, alt, more = 'loading="lazy"') => `<img src="${app}phone-${name}.avif" width="540" height="1200" alt="${alt}" ${more}>`;
  const each = (list, make) => list.map(make).join('\n');
  return `<!doctype html>
<html lang="${lang}" dir="${fa ? 'rtl' : 'ltr'}" data-skin="nava" data-light="moon">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1, viewport-fit=cover">
<!--head-->
<link rel="preload" href="${app}phone-home-moon.avif" as="image" type="image/avif" fetchpriority="high">
<link rel="stylesheet" href="${root}style.css">
<link rel="stylesheet" href="${root}android.css">
<script>
  try { var skin = localStorage.getItem('nava.skin'); if (skin) document.documentElement.dataset.skin = skin; } catch (e) { /* private mode */ }
</script>
<!--data-->
<script type="module" src="${root}js/android.js"></script>
</head>
<body class="android">
<a class="skip" href="#main">${t.skip}</a>
<header class="bar is-solid" id="top">
  <a class="brand" href="${home}"><img src="${root}img/logo-64.png" alt="" width="32" height="32"><span>${t.home}</span></a>
  <nav class="bar-nav" aria-label="${t.nav}">
    <a href="#subtitles">${t.navSubs}</a>
    <a href="#picture">${t.navPicture}</a>
    <a href="#tv">${t.navTv}</a>
    <a href="#files">${t.navFiles}</a>
    <a href="#install">${t.navInstall}</a>
    <a href="#faq">${t.navFaq}</a>
  </nav>
  <div class="bar-tools">
    <a class="tool tool--lang" href="${root}${ANDROID.paths[other]}" hreflang="${other}" lang="${other}" aria-label="${t.other}">${t.otherShort}</a>
    <a class="tool tool--cta" href="#files">${t.get}</a>
  </div>
</header>
<main id="main">
  <section class="a-hero" aria-labelledby="heroTitle">
    <div class="a-window" aria-hidden="true"></div>
    <div class="wrap a-hero-grid">
      <div class="a-pitch">
        <h1 id="heroTitle">${t.h1} <span>${t.h1sub}</span></h1>
        <p class="lede">${t.lede}</p>
        <a class="get get--windows" data-rel-href="android.arm64">
          ${PHONE}
          <span class="get-name">${t.cta}</span>
          <small class="get-facts">${t.facts}</small>
        </a>
        <p class="fine">${t.ctaNote}</p>
      </div>
      <div class="a-stand">
        <div class="phone">${shot('home-moon', t.heroAlt, 'fetchpriority="high" data-phone')}</div>
        <div class="a-films" role="group" aria-label="${t.films}" data-films>
${each(['moon', 'lanterns', 'aurora'], (f, i) => `          <button type="button" data-film="${f}" aria-pressed="${!i}" aria-label="${t.filmNames[f]}"><img src="${root}img/app/poster-${f}.avif" width="240" height="360" alt=""></button>`)}
          <p>${t.filmNote}</p>
        </div>
      </div>
    </div>
  </section>

  <section class="section wrap" id="subtitles" aria-labelledby="subsTitle">
    <h2 id="subsTitle">${t.subsTitle}</h2>
    <div class="phone phone--wide"><img src="${app}phone-wide.avif" width="1600" height="720" alt="${t.subsAlt}" loading="lazy"></div>
    <dl class="a-points">
${each(t.subs, ([k, v]) => `      <div><dt>${k}</dt><dd>${v}</dd></div>`)}
    </dl>
    <p class="a-note">${t.subsNote}</p>
  </section>

  <section class="section a-band" id="picture" aria-labelledby="pictureTitle">
    <div class="wrap">
      <h2 id="pictureTitle">${t.pictureTitle}</h2>
      <figure class="inspect">
        <div class="wipe" data-wipe>
          <img src="${root}img/app/android-after.avif" width="1600" height="900" alt="" loading="lazy">
          <img class="before" src="${root}img/app/android-before.avif" width="1600" height="900" alt="" loading="lazy">
          <span class="splitter" aria-hidden="true"></span>
          <span class="side-tag side-tag--before">${t.off}</span><span class="side-tag side-tag--after">${t.on}</span>
          <input type="range" dir="ltr" min="0" max="100" value="50" aria-label="${t.compare}" data-compare>
        </div>
        <figcaption><p>${t.pictureText}</p></figcaption>
      </figure>
      <dl class="a-looks">
${each(t.looks, ([k, v]) => `        <div><dt>${k}</dt><dd>${v}</dd></div>`)}
      </dl>
      <p class="a-note">${t.pictureNote}</p>
    </div>
  </section>

  <section class="section wrap a-side" id="tv" aria-labelledby="tvTitle">
    <div class="phone">${shot('tv', t.tvAlt)}</div>
    <div>
      <h2 id="tvTitle">${t.tvTitle}</h2>
      <p class="a-lead">${t.tvText}</p>
      <ul class="a-list">
${each(t.tv, (x) => `        <li>${x}</li>`)}
      </ul>
      <p class="a-note">${t.tvNote}</p>
    </div>
  </section>

  <section class="section a-band" aria-labelledby="galleryTitle">
    <div class="wrap">
      <h2 id="galleryTitle">${t.galleryTitle}</h2>
      <div class="a-gallery">
${each(t.gallery, ([name, text]) => `        <figure><div class="phone">${shot(name, '')}</div><figcaption>${text}</figcaption></figure>`)}
      </div>
    </div>
  </section>

  <section class="section wrap" id="files" aria-labelledby="filesTitle">
    <h2 id="filesTitle">${t.filesTitle}</h2>
    <p class="a-lead">${t.filesIntro}</p>
    <dl class="spec">
      <div><dt>${t.version}</dt><dd data-rel="android.version"></dd></div>
      <div><dt>${t.date}</dt><dd data-rel="android.date"></dd></div>
      <div><dt>${t.needs}</dt><dd>${t.needsText}</dd></div>
      <div><dt>${t.news}</dt><dd><a data-rel-href="android.notes">GitHub</a></dd></div>
    </dl>
    <ul class="a-files">
${each(t.files, ([kind, name, best, text]) => `      <li${best ? ' class="is-best"' : ''}>
        <h3><bdi>${name}</bdi>${best ? ` <span>${best}</span>` : ''}</h3>
        <p>${text}</p>
        <a class="btn ${best ? 'btn--primary' : 'btn--ghost'}" data-rel-href="android.${kind}">${t.download} <small data-rel="android.${kind}.size"></small></a>
        <div class="hash"><span>SHA-256</span><button type="button" class="copy" data-copy="sha-${kind}">${t.copy}</button><code dir="ltr" id="sha-${kind}" data-rel="android.${kind}.sha"></code></div>
      </li>`)}
    </ul>
    <p class="a-note">${t.cert} <code dir="ltr">${FINGERPRINT}</code></p>
  </section>

  <section class="section a-band" id="install" aria-labelledby="installTitle">
    <div class="wrap a-install">
      <div>
        <h2 id="installTitle">${t.installTitle}</h2>
        <ol class="a-steps">
${each(t.install, (x) => `          <li>${x}</li>`)}
        </ol>
      </div>
      <div class="a-asides">
        <h3>${t.whyTitle}</h3>
        <p>${t.why}</p>
        <h3>${t.updateTitle}</h3>
        <p>${t.update}</p>
      </div>
    </div>
  </section>

  <section class="section wrap a-two" id="help" aria-labelledby="helpTitle">
    <h2 id="helpTitle">${t.helpTitle}</h2>
    <div class="faq-list">
${each(t.help, ([q, a]) => `      <details name="help"><summary>${q}</summary><p>${a}</p></details>`)}
      <p class="a-note">${t.helpMore}</p>
    </div>
  </section>

  <section class="section wrap a-two" id="privacy" aria-labelledby="privacyTitle">
    <h2 id="privacyTitle">${t.privacyTitle}</h2>
    <div>
      <p>${t.privacyIntro}</p>
      <table class="a-table">
        <thead><tr><th scope="col">${t.when}</th><th scope="col">${t.what}</th></tr></thead>
        <tbody>
${each(t.privacy, ([k, v]) => `          <tr><th scope="row">${k}</th><td>${v}</td></tr>`)}
        </tbody>
      </table>
      <p class="a-note">${t.permissions}</p>
    </div>
  </section>

  <section class="section wrap a-two" id="faq" aria-labelledby="faqTitle">
    <h2 id="faqTitle">${t.faqTitle}</h2>
    <div class="faq-list">
${each(t.faq, ([q, a]) => `      <details name="faq"><summary>${q}</summary><p>${a}</p></details>`)}
    </div>
  </section>

  <section class="section a-band" aria-labelledby="pcTitle">
    <div class="wrap a-side a-side--pc">
      <div>
        <h2 id="pcTitle">${t.pcTitle}</h2>
        <p class="a-lead">${t.pcText}</p>
        <a class="btn btn--ghost" href="${home}#download">${t.pcLink}</a>
      </div>
      <img class="a-pc" src="${app}home-moon.avif" width="1600" height="907" alt="${t.pcAlt}" loading="lazy">
    </div>
  </section>
</main>
<footer class="foot"><div class="wrap guide-foot">
  <a href="${home}">${t.home}</a>
  <a href="${REPO}">${t.source}</a>
  <a href="${REPO}/blob/main/CHANGELOG.md">${t.changes}</a>
  <a href="${REPO}/issues/new/choose">${t.issue}</a>
  <a href="${home}privacy/">${t.policy}</a>
  <a href="${root}${ANDROID.paths[other]}" hreflang="${other}" lang="${other}">${t.langHome}</a>
</div></footer>
</body>
</html>
`;
}
