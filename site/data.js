// Content for the scripts of the home page. Its Persian text is in .github/scripts/home-text.mjs.
// Translations of the demo lines were written for this page; the app itself translates with Google or Gemini.

/** The 20 subtitle languages of the app, with their own names and a speech-synthesis locale. */
export const LANGS = [
  { code: 'en', name: 'English', en: 'English', fa: 'انگلیسی', tts: 'en-US' },
  { code: 'fa', name: 'فارسی', en: 'Persian', fa: 'فارسی', tts: 'fa-IR', rtl: true },
  { code: 'ar', name: 'العربية', en: 'Arabic', fa: 'عربی', tts: 'ar-SA', rtl: true },
  { code: 'es', name: 'Español', en: 'Spanish', fa: 'اسپانیایی', tts: 'es-ES' },
  { code: 'fr', name: 'Français', en: 'French', fa: 'فرانسوی', tts: 'fr-FR' },
  { code: 'de', name: 'Deutsch', en: 'German', fa: 'آلمانی', tts: 'de-DE' },
  { code: 'it', name: 'Italiano', en: 'Italian', fa: 'ایتالیایی', tts: 'it-IT' },
  { code: 'pt', name: 'Português', en: 'Portuguese', fa: 'پرتغالی', tts: 'pt-BR' },
  { code: 'ru', name: 'Русский', en: 'Russian', fa: 'روسی', tts: 'ru-RU' },
  { code: 'uk', name: 'Українська', en: 'Ukrainian', fa: 'اوکراینی', tts: 'uk-UA' },
  { code: 'pl', name: 'Polski', en: 'Polish', fa: 'لهستانی', tts: 'pl-PL' },
  { code: 'nl', name: 'Nederlands', en: 'Dutch', fa: 'هلندی', tts: 'nl-NL' },
  { code: 'tr', name: 'Türkçe', en: 'Turkish', fa: 'ترکی', tts: 'tr-TR' },
  { code: 'hi', name: 'हिन्दी', en: 'Hindi', fa: 'هندی', tts: 'hi-IN' },
  { code: 'ur', name: 'اردو', en: 'Urdu', fa: 'اردو', tts: 'ur-PK', rtl: true },
  { code: 'id', name: 'Bahasa Indonesia', en: 'Indonesian', fa: 'اندونزیایی', tts: 'id-ID' },
  { code: 'vi', name: 'Tiếng Việt', en: 'Vietnamese', fa: 'ویتنامی', tts: 'vi-VN' },
  { code: 'zh', name: '中文', en: 'Chinese', fa: 'چینی', tts: 'zh-CN' },
  { code: 'ja', name: '日本語', en: 'Japanese', fa: 'ژاپنی', tts: 'ja-JP' },
  { code: 'ko', name: '한국어', en: 'Korean', fa: 'کره‌ای', tts: 'ko-KR' },
];

/** The hero headline, set as a subtitle. */
export const HERO = {
  en: 'Watch without language barriers.',
  fa: 'بدون مرز زبان تماشا کنید.',
  ar: 'شاهد دون حواجز لغوية.',
  es: 'Mira sin barreras de idioma.',
  fr: 'Regardez sans barrière de langue.',
  de: 'Schau ohne Sprachbarrieren.',
  it: 'Guarda senza barriere linguistiche.',
  pt: 'Assista sem barreiras de idioma.',
  ru: 'Смотрите без языковых барьеров.',
  uk: 'Дивіться без мовних бар’єрів.',
  pl: 'Oglądaj bez barier językowych.',
  nl: 'Kijk zonder taalbarrières.',
  tr: 'Dil engeli olmadan izleyin.',
  hi: 'भाषा की बाधा के बिना देखें।',
  ur: 'زبان کی رکاوٹ کے بغیر دیکھیں۔',
  id: 'Tonton tanpa hambatan bahasa.',
  vi: 'Xem phim không rào cản ngôn ngữ.',
  zh: '观看影片，不再有语言障碍。',
  ja: '言葉の壁を越えて観よう。',
  ko: '언어의 장벽 없이 감상하세요.',
};

/** Four lines of the demo film, spoken in Spanish. */
export const CUES = [
  { from: 0.6, to: 5.6, es: 'La luna brilla sobre el mar.', tr: {
    en: 'The moon shines over the sea.', fa: 'ماه بر فراز دریا می‌درخشد.', ar: 'القمر يضيء فوق البحر.', fr: 'La lune brille sur la mer.',
    de: 'Der Mond scheint über dem Meer.', it: 'La luna splende sul mare.', pt: 'A lua brilha sobre o mar.', ru: 'Луна сияет над морем.',
    uk: 'Місяць сяє над морем.', pl: 'Księżyc świeci nad morzem.', nl: 'De maan schijnt boven de zee.', tr: 'Ay denizin üzerinde parlıyor.',
    hi: 'समुद्र के ऊपर चाँद चमक रहा है।', ur: 'سمندر کے اوپر چاند چمک رہا ہے۔', id: 'Bulan bersinar di atas laut.', vi: 'Trăng sáng trên mặt biển.',
    zh: '月亮照在海面上。', ja: '月が海の上で輝いている。', ko: '달이 바다 위에서 빛난다.' } },
  { from: 6.6, to: 11.4, es: 'Mira el cielo.', tr: {
    en: 'Look at the sky.', fa: 'آسمان را نگاه کن.', ar: 'انظر إلى السماء.', fr: 'Regarde le ciel.', de: 'Sieh dir den Himmel an.',
    it: 'Guarda il cielo.', pt: 'Olhe para o céu.', ru: 'Посмотри на небо.', uk: 'Подивись на небо.', pl: 'Spójrz na niebo.',
    nl: 'Kijk naar de lucht.', tr: 'Gökyüzüne bak.', hi: 'आसमान की ओर देखो।', ur: 'آسمان کی طرف دیکھو۔', id: 'Lihatlah langit.',
    vi: 'Nhìn bầu trời kìa.', zh: '看看天空。', ja: '空を見て。', ko: '하늘을 봐.' } },
  { from: 12.4, to: 17.6, es: 'Volveremos a casa antes del amanecer.', tr: {
    en: 'We’ll be home before dawn.', fa: 'پیش از سپیده‌دم به خانه برمی‌گردیم.', ar: 'سنعود إلى البيت قبل الفجر.', fr: 'Nous rentrerons avant l’aube.',
    de: 'Wir sind vor der Morgendämmerung zu Hause.', it: 'Torneremo a casa prima dell’alba.', pt: 'Voltaremos para casa antes do amanhecer.', ru: 'Мы вернёмся домой до рассвета.',
    uk: 'Ми повернемося додому до світанку.', pl: 'Wrócimy do domu przed świtem.', nl: 'We zijn thuis voor zonsopgang.', tr: 'Gün doğmadan eve döneriz.',
    hi: 'हम सुबह होने से पहले घर लौट आएँगे।', ur: 'ہم صبح ہونے سے پہلے گھر لوٹ آئیں گے۔', id: 'Kita akan pulang sebelum fajar.', vi: 'Chúng ta sẽ về nhà trước bình minh.',
    zh: '我们会在天亮前回家。', ja: '夜明け前に家に帰ろう。', ko: '동이 트기 전에 집에 돌아갈 거야.' } },
  { from: 18.4, to: 23.4, es: 'Escucha el viento.', tr: {
    en: 'Listen to the wind.', fa: 'به صدای باد گوش کن.', ar: 'استمع إلى الريح.', fr: 'Écoute le vent.', de: 'Hör auf den Wind.',
    it: 'Ascolta il vento.', pt: 'Ouça o vento.', ru: 'Послушай ветер.', uk: 'Послухай вітер.', pl: 'Posłuchaj wiatru.',
    nl: 'Luister naar de wind.', tr: 'Rüzgârı dinle.', hi: 'हवा को सुनो।', ur: 'ہوا کو سنو۔', id: 'Dengarkan angin.',
    vi: 'Hãy lắng nghe tiếng gió.', zh: '听听风声。', ja: '風の音を聞いて。', ko: '바람 소리를 들어 봐.' } },
];
export const DEMO_LENGTH = 24;

/** Learning mode: what a Spanish word means (in the page's language). */
export const GLOSS = {
  el: { base: 'el', en: 'the (masculine)', fa: 'حرف تعریف مذکر' },
  la: { base: 'la', en: 'the (feminine)', fa: 'حرف تعریف مؤنث' },
  luna: { base: 'la luna', en: 'the moon', fa: 'ماه' },
  brilla: { base: 'brillar', en: 'to shine; here: it shines', fa: 'درخشیدن؛ اینجا: می‌درخشد' },
  sobre: { base: 'sobre', en: 'over, on', fa: 'روی، بر فراز' },
  mar: { base: 'el mar', en: 'the sea', fa: 'دریا' },
  mira: { base: 'mirar', en: 'to look; here: look!', fa: 'نگاه کردن؛ اینجا: نگاه کن!' },
  cielo: { base: 'el cielo', en: 'the sky', fa: 'آسمان' },
  volveremos: { base: 'volver', en: 'to return; here: we’ll return', fa: 'برگشتن؛ اینجا: برمی‌گردیم' },
  a: { base: 'a', en: 'to', fa: 'به' },
  casa: { base: 'la casa', en: 'house, home', fa: 'خانه' },
  antes: { base: 'antes de', en: 'before', fa: 'پیش از' },
  del: { base: 'de + el', en: 'of the', fa: 'ـِ (de + el)' },
  amanecer: { base: 'el amanecer', en: 'dawn, daybreak', fa: 'سپیده‌دم' },
  escucha: { base: 'escuchar', en: 'to listen; here: listen!', fa: 'گوش دادن؛ اینجا: گوش کن!' },
  viento: { base: 'el viento', en: 'the wind', fa: 'باد' },
};

/** The tour video's chapters: start time (s), picture in docs/tour, and the narration of each scene. */
/** The invented films on the page; every picture of them is our own render. */
export const FILMS = {
  moon: { en: 'Moon Harbor', fa: 'بندر ماه' }, lanterns: { en: 'A Thousand Lanterns', fa: 'هزار فانوس' }, aurora: { en: 'Northern Light', fa: 'نور شمالی' }, orbit: { en: 'Orbit Nine', fa: 'مدار نهم' },
  city: { en: 'City of Glass', fa: 'شهر شیشه‌ای' }, desert: { en: 'Salt Road', fa: 'جادهٔ نمک' }, forest: { en: 'Cedar Fog', fa: 'مه سدر' },
};

export const CHAPTERS = [
  { id: 'library', t: 9.6,
    en: ['Library', 'Browse films by poster, season and episode. Spot missing episodes.', 'Pick up where you left off, even after moving or renaming a file. The home page takes its light from that film.'],
    fa: ['کتابخانه', 'سریال‌ها را فصل‌به‌فصل ببینید و قسمت‌های جاافتاده را پیدا کنید.', 'حتی پس از جابه‌جایی یا تغییر نام فایل، از همان‌جا ادامه دهید. صفحهٔ خانه هم نورش را از همان فیلم می‌گیرد.'] },
  { id: 'captions', t: 14.4,
    en: ['Smart subtitles', 'Translate subtitles as you watch, or generate them from speech.', 'Works with subtitle files, embedded tracks, online subtitles and YouTube.'],
    fa: ['زیرنویس هوشمند', 'زیرنویس را هنگام پخش ترجمه کنید یا از روی گفتار بسازید.', 'با فایل زیرنویس، زیرنویس داخل فیلم، زیرنویس آنلاین و یوتیوب کار می‌کند.'] },
  { id: 'languages', t: 19.2,
    en: ['20 languages', 'Choose from 20 languages. Click a word to learn its meaning.', 'Bilingual mode shows the original line above the translation.'],
    fa: ['۲۰ زبان', 'از میان ۲۰ زبان انتخاب کنید و با کلیک روی هر واژه، معنی آن را ببینید.', 'حالت دوزبانه جملهٔ اصلی را بالای ترجمه نشان می‌دهد.'] },
  { id: 'voice', t: 24,
    en: ['Voice-over', 'Hear translated lines aloud or sync a dub from a different cut.', 'The film’s own sound steps back while a line is read.'],
    fa: ['صداگذاری', 'ترجمه را با صدای دلخواه بشنوید یا دوبلهٔ نسخه‌ای دیگر را هماهنگ کنید.', 'هنگام خواندن هر جمله، صدای خود فیلم آرام‌تر می‌شود.'] },
  { id: 'assistant', t: 28.8,
    en: ['Assistant', 'Ask for a recap up to this moment, without spoiling the ending.', 'Ask about a scene, a character or a phrase. Needs a free Gemini key.'],
    fa: ['دستیار', 'بدون لو رفتن ادامهٔ داستان، خلاصهٔ فیلم را تا همین لحظه بخوانید.', 'دربارهٔ یک صحنه، شخصیت یا عبارت بپرسید. به کلید رایگان Gemini نیاز دارد.'] },
  { id: 'restore', t: 33.6,
    en: ['Restore old films', 'Reduce noise and restore faded colors. Compare the same frame.', 'Deblocking, black-bar removal and automatic telecine detection are included.'],
    fa: ['بازسازی فیلم قدیمی', 'نویز و رنگ‌پریدگی فیلم را کم کنید و همان قاب را مقایسه کنید.', 'رفع بلوک‌شدگی، حذف نوار سیاه و تشخیص خودکار تله‌سینه هم هست.'] },
  { id: 'upscale', t: 38.4,
    en: ['Upscaling', 'Sharpen films and anime with upscaling that adapts to your GPU.', 'NVIDIA RTX Video, Intel VSR, FSRCNNX and Anime4K.'],
    fa: ['افزایش وضوح', 'برای فیلم و انیمه، وضوح تصویر را متناسب با توان دستگاه بالا ببرید.', 'NVIDIA RTX Video، Intel VSR، FSRCNNX و Anime4K.'] },
  { id: 'audio', t: 43.2,
    en: ['Clear dialogue', 'Bring dialogue forward. Soften loud scenes with Night mode.', 'An equalizer and loudness leveling work together without clipping.'],
    fa: ['گفت‌وگوی واضح', 'گفت‌وگو را واضح‌تر بشنوید و شب‌ها بلندی صدا را کاهش دهید.', 'اکولایزر و یکنواخت‌سازی بلندی صدا بدون اعوجاج با هم کار می‌کنند.'] },
  { id: 'tv', t: 48,
    en: ['Live TV', 'Browse the live TV guide and set reminders before a show starts.', 'M3U and Xtream playlists, with stream health at a glance.'],
    fa: ['تلویزیون زنده', 'جدول پخش تلویزیون را ببینید و برای برنامه‌ها یادآور بگذارید.', 'فهرست‌های M3U و Xtream، همراه با وضعیت کیفیت پخش.'] },
  { id: 'remote', t: 52.8,
    en: ['Phone remote', 'On a trusted local network, scan the code to control Nava by phone.', 'Off by default, and only phones that scanned the code can connect.'],
    fa: ['کنترل با گوشی', 'در یک شبکهٔ مطمئن، کد را اسکن کنید و با گوشی پخش را کنترل کنید.', 'به‌طور پیش‌فرض خاموش است و فقط گوشی‌ای که کد را اسکن کرده وصل می‌شود.'] },
  { id: 'themes', t: 57.6,
    en: ['Skins and languages', 'Pick one of eleven skins and switch between English and Persian.', 'Mica on Windows 11, media keys and jump lists.'],
    fa: ['پوسته و زبان', 'از میان یازده پوسته و دو زبان فارسی و انگلیسی انتخاب کنید.', 'افکت Mica در ویندوز ۱۱، کلیدهای رسانه‌ای و Jump List.'] },
  { id: 'update', t: 62.4,
    en: ['Verified updates', 'Update from Settings. Nava checks the download before installation.', 'The installer must match the SHA-256 that GitHub publishes.'],
    fa: ['به‌روزرسانی مطمئن', 'نوا فایل به‌روزرسانی را پیش از نصب با نسخهٔ گیت‌هاب تطبیق می‌دهد.', 'نصب‌کننده باید با SHA-256 منتشرشده در گیت‌هاب یکی باشد.'] },
];

/** The app's skins (ThemeService.cs): page background, text, the two accents. */
export const SKINS = [
  { id: 'nava', en: 'Nava', fa: 'نوا', bg: '#0A101E', text: '#F3F6FD', a: '#35D6C5', b: '#5B8CFF', meta: '#070B16' },
  { id: 'midnight', en: 'Midnight', fa: 'نیمه‌شب', bg: '#0E1017', text: '#F3F5FA', a: '#7C5CFF', b: '#22D3EE', meta: '#0E1017' },
  { id: 'aurora', en: 'Aurora', fa: 'شفق قطبی', bg: '#0B1513', text: '#EEF7F4', a: '#10B981', b: '#38BDF8', meta: '#0B1513' },
  { id: 'sunset', en: 'Sunset', fa: 'غروب', bg: '#160F0F', text: '#FBF3F1', a: '#FF5E62', b: '#FFB347', meta: '#160F0F' },
  { id: 'ocean', en: 'Ocean', fa: 'اقیانوس', bg: '#09121F', text: '#EEF4FC', a: '#3B82F6', b: '#06B6D4', meta: '#09121F' },
  { id: 'rose', en: 'Night Rose', fa: 'رز شب', bg: '#150D13', text: '#FAF1F6', a: '#F43F5E', b: '#A855F7', meta: '#150D13' },
  { id: 'gold', en: 'Gold', fa: 'طلایی', bg: '#14120D', text: '#FAF6EC', a: '#F59E0B', b: '#FDE047', meta: '#14120D' },
  { id: 'graphite', en: 'Graphite', fa: 'گرافیت', bg: '#121214', text: '#F4F4F5', a: '#E4E4E7', b: '#A1A1AA', meta: '#121214' },
  { id: 'pearl', en: 'Pearl', fa: 'مروارید', bg: '#F3F4F8', text: '#12141C', a: '#6D5DFC', b: '#EC4899', meta: '#FFFFFF' },
  { id: 'sakura', en: 'Blossom', fa: 'شکوفه', bg: '#FBF5F7', text: '#1F1519', a: '#E11D74', b: '#F97316', meta: '#FFFFFF' },
];

/** Player shortcuts (PlayerPage.xaml.cs). `keys` are matched against KeyboardEvent.key; `shown` is what the caps say. */
export const KEYS = [
  { en: 'Playback', fa: 'پخش', items: [
    { shown: ['Space'], keys: [' ', 'k'], en: 'Play or pause', fa: 'پخش یا مکث' },
    { shown: ['←', '→'], keys: ['ArrowLeft', 'ArrowRight'], en: 'Seek; with Shift, 1 second', fa: 'جلو و عقب؛ با Shift یک ثانیه' },
    { shown: ['J', 'L'], keys: ['j', 'l'], en: 'Back or forward 10 seconds', fa: '۱۰ ثانیه عقب یا جلو' },
    { shown: ['[', ']'], keys: ['[', ']'], en: 'Slower or faster', fa: 'آهسته‌تر یا تندتر' },
    { shown: [',', '.'], keys: [',', '.'], en: 'Step one frame', fa: 'یک فریم جابه‌جایی' },
    { shown: ['F'], keys: ['f'], en: 'Full screen', fa: 'تمام‌صفحه' },
    { shown: ['B'], keys: ['b'], en: 'Repeat from A to B', fa: 'تکرار از نقطهٔ A تا B' },
  ] },
  { en: 'Subtitles', fa: 'زیرنویس', items: [
    { shown: ['C'], keys: ['c'], en: 'Translated subtitles on or off', fa: 'روشن یا خاموش کردن زیرنویس ترجمه‌شده' },
    { shown: ['W'], keys: ['w'], en: 'Learning mode: click a word for its meaning', fa: 'حالت یادگیری: کلیک روی واژه برای دیدن معنی' },
    { shown: ['V'], keys: ['v'], en: 'Next subtitle track', fa: 'زیرنویس بعدی' },
    { shown: ['Z', 'X'], keys: ['z', 'x'], en: 'Subtitles earlier or later', fa: 'زیرنویس زودتر یا دیرتر' },
    { shown: ['Ctrl', 'F'], en: 'Search the dialogue', fa: 'جست‌وجو در گفت‌وگوها' },
  ] },
  { en: 'Sound and voice', fa: 'صدا و صداگذاری', items: [
    { shown: ['↑', '↓'], keys: ['ArrowUp', 'ArrowDown'], en: 'Volume', fa: 'بلندی صدا' },
    { shown: ['M'], keys: ['m'], en: 'Mute', fa: 'بی‌صدا' },
    { shown: ['A'], keys: ['a'], en: 'Next audio track', fa: 'صدای بعدی' },
    { shown: ['E'], keys: ['e'], en: 'Clearer dialogue', fa: 'گفت‌وگوی واضح‌تر' },
    { shown: ['Q'], keys: ['q'], en: 'Night mode: soften loud scenes', fa: 'حالت شب: آرام کردن صحنه‌های پرصدا' },
    { shown: ['Ctrl', 'D'], en: 'AI voice-over on or off', fa: 'روشن یا خاموش کردن صداگذاری هوشمند' },
  ] },
  { en: 'Tools', fa: 'ابزارها', items: [
    { shown: ['G'], keys: ['g'], en: 'Ask the assistant', fa: 'پرسیدن از دستیار' },
    { shown: ['S'], keys: ['s'], en: 'Screenshot', fa: 'عکس از صفحه' },
    { shown: ['I'], keys: ['i'], en: 'File and playback info', fa: 'اطلاعات فایل و پخش' },
    { shown: ['T'], keys: ['t'], en: 'Sleep timer', fa: 'زمان‌سنج خواب' },
    { shown: ['?'], keys: ['?'], en: 'All shortcuts', fa: 'همهٔ میان‌برها' },
  ] },
];

/** Online features (all off on a new installation) and what each one sends. Checked against the source. */
export const ONLINE = [
  { id: 'translate',
    en: ['Translate subtitles', 'Subtitle text, never the video, goes to Google Translate, or to Gemini if you add a key.'],
    fa: ['ترجمهٔ زیرنویس', 'متن زیرنویس، و نه خود ویدیو، به Google Translate فرستاده می‌شود، یا اگر کلید بدهید به Gemini.'] },
  { id: 'voice',
    en: ['Voice-over', 'Translated subtitle lines go to Microsoft’s online speech service.'],
    fa: ['صداگذاری', 'جمله‌های ترجمه‌شده به سرویس گفتار آنلاین مایکروسافت فرستاده می‌شود.'] },
  { id: 'speech',
    en: ['Subtitles from speech', 'Nava listens on your PC and the sound stays there. Only with your own Groq or Gemini key can short pieces of a film’s sound go to that service.'],
    fa: ['زیرنویس از روی گفتار', 'نوا روی کامپیوتر خودتان گوش می‌دهد و صدا همان‌جا می‌ماند. فقط با کلید Groq یا Gemini خودتان تکه‌های کوتاه صدای فیلم به آن سرویس می‌رود.'] },
  { id: 'search',
    en: ['Find subtitles online', 'The film’s title and a fingerprint of the file go to subtitle sites such as OpenSubtitles.'],
    fa: ['پیدا کردن زیرنویس از اینترنت', 'عنوان فیلم و اثر انگشت فایل به سایت‌های زیرنویس مانند OpenSubtitles فرستاده می‌شود.'] },
  { id: 'recognize',
    en: ['Recognize films and series', 'The title taken from the file name goes to TVmaze, and to TMDB if you add a key.'],
    fa: ['شناسایی فیلم و سریال', 'عنوانی که از نام فایل برداشته می‌شود به TVmaze فرستاده می‌شود، و اگر کلید بدهید به TMDB.'] },
  { id: 'assistant',
    en: ['Assistant', 'The subtitles up to this moment go to Gemini, with your key. A still frame goes only when you ask about the scene.'],
    fa: ['دستیار', 'زیرنویس تا همین لحظه با کلید خودتان به Gemini می‌رود. تصویر صحنه فقط وقتی فرستاده می‌شود که دربارهٔ آن بپرسید.'] },
  { id: 'updates',
    en: ['Check for updates', 'A request for the latest release goes to GitHub when you click Check. The tool that opens online videos looks for its own updates there every few days, unless you switch that off.'],
    fa: ['بررسی به‌روزرسانی', 'با زدن دکمهٔ بررسی، درخواستی برای آخرین نسخه به گیت‌هاب می‌رود. ابزاری که ویدیوهای آنلاین را باز می‌کند هم هر چند روز آنجا دنبال نسخهٔ تازهٔ خودش می‌گردد، مگر این که خاموشش کنید.'] },
];

/** Short English/Persian strings used by app.js. */
export const UI = {
  en: {
    playFrom: (t) => `Play from ${t}`,
    nothingTitle: 'Nothing.',
    nothingText: 'Nava plays your files offline.',
    noVoice: (lang) => `Your browser has no ${lang} voice. Try another language, or Nava itself.`,
    noSpeech: 'Your browser can’t read text aloud.',
    copied: 'Copied',
    pause: 'Pause', play: 'Play',
    railPause: 'Pause the language rotation', railPlay: 'Resume the language rotation',
    glossBase: 'Dictionary form',
    ctrlNote: 'Shortcuts with Ctrl are shown only, so your browser keeps its own.',
  },
  fa: {
    playFrom: (t) => `پخش از ${t}`,
    nothingTitle: 'هیچ چیز.',
    nothingText: 'نوا فایل‌های شما را بدون اینترنت پخش می‌کند.',
    noVoice: (lang) => `مرورگر شما صدایی برای ${lang} ندارد. زبان دیگری را امتحان کنید، یا خود نوا را.`,
    noSpeech: 'مرورگر شما نمی‌تواند متن را با صدا بخواند.',
    copied: 'کپی شد',
    pause: 'مکث', play: 'پخش',
    railPause: 'توقف چرخش زبان‌ها', railPlay: 'ادامهٔ چرخش زبان‌ها',
    glossBase: 'شکل پایه',
    ctrlNote: 'میان‌برهای Ctrl فقط نمایش داده می‌شوند تا میان‌برهای مرورگر شما دست‌نخورده بمانند.',
  },
};
