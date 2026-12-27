"""Fetches the Fluent UI System Icons the app uses (Microsoft, MIT) and writes them as vector drawables.
The Windows app draws with Segoe Fluent Icons; this is the same family.   python tools/make_icons.py"""
import concurrent.futures as cf, pathlib, re, sys, urllib.request
OUT = pathlib.Path(__file__).parent.parent / 'app/src/main/res/drawable'
CDN = 'https://cdn.jsdelivr.net/npm/@fluentui/svg-icons@1.1.348/icons/'
# our name: Fluent name (size and style included)
ICONS = {
    'home': 'home_24_regular', 'home_on': 'home_24_filled', 'library': 'image_multiple_24_regular', 'library_on': 'image_multiple_24_filled',
    'music': 'music_note_2_24_regular', 'music_on': 'music_note_2_24_filled', 'tv': 'tv_24_regular', 'tv_on': 'tv_24_filled',
    'settings': 'settings_24_regular', 'settings_on': 'settings_24_filled',
    'play': 'play_24_filled', 'play_line': 'play_24_regular', 'pause': 'pause_24_filled', 'next': 'next_24_filled', 'previous': 'previous_24_filled',
    'back10': 'skip_back_10_28_regular', 'forward10': 'skip_forward_10_28_regular', 'stop': 'stop_24_regular',
    'speed': 'top_speed_24_regular', 'captions': 'closed_caption_24_regular', 'captions_on': 'closed_caption_24_filled', 'translate': 'translate_24_regular',
    'audio': 'speaker_2_24_regular', 'mute': 'speaker_mute_24_regular', 'headphones': 'headphones_24_regular', 'equalizer': 'device_eq_24_regular',
    'sparkle': 'sparkle_24_filled', 'sparkle_line': 'sparkle_24_regular', 'wand': 'image_sparkle_24_regular', 'voice': 'mic_24_regular', 'chat': 'chat_sparkle_24_regular',
    'list': 'apps_list_24_regular', 'queue': 'navigation_play_20_regular', 'more': 'more_horizontal_24_regular', 'more_v': 'more_vertical_24_regular',
    'back': 'chevron_left_24_regular', 'forward': 'chevron_right_24_regular', 'down': 'chevron_down_24_regular', 'up': 'chevron_up_24_regular',
    'close': 'dismiss_24_regular', 'check': 'checkmark_24_regular', 'add': 'add_24_regular', 'remove': 'subtract_24_regular', 'delete': 'delete_24_regular',
    'search': 'search_24_regular', 'link': 'link_24_regular', 'paste': 'clipboard_paste_24_regular', 'folder': 'folder_open_24_regular', 'file': 'document_arrow_right_24_regular',
    'star': 'star_24_filled', 'star_line': 'star_24_regular', 'heart': 'heart_24_regular', 'heart_on': 'heart_24_filled',
    'lock': 'lock_closed_24_regular', 'unlock': 'lock_open_24_regular', 'pip': 'picture_in_picture_24_regular', 'rotate': 'phone_screen_time_24_regular',
    'fit': 'scale_fit_24_regular', 'fullscreen': 'full_screen_maximize_24_regular', 'fullscreen_exit': 'full_screen_minimize_24_regular',
    'brightness': 'brightness_high_24_regular', 'moon': 'weather_moon_24_regular', 'timer': 'timer_24_regular', 'repeat': 'arrow_repeat_all_24_regular', 'repeat_one': 'arrow_repeat_1_24_regular',
    'shuffle': 'arrow_shuffle_24_regular', 'camera': 'camera_24_regular', 'info': 'info_24_regular', 'palette': 'color_24_regular', 'language': 'local_language_24_regular',
    'text': 'text_font_size_24_regular', 'shield': 'shield_checkmark_24_regular', 'key': 'key_24_regular', 'globe': 'globe_24_regular', 'refresh': 'arrow_clockwise_24_regular',
    'restart': 'arrow_counterclockwise_24_regular', 'sort': 'arrow_sort_24_regular', 'filter': 'filter_24_regular', 'grid': 'grid_24_regular', 'cloud': 'cloud_arrow_down_24_regular',
    'film': 'movies_and_tv_24_regular', 'series': 'video_clip_multiple_24_regular', 'clip': 'video_clip_24_regular', 'person': 'person_24_regular', 'album': 'cd_16_regular',
    'eye': 'eye_24_regular', 'share': 'share_24_regular', 'history': 'history_24_regular', 'signal': 'live_24_regular', 'loop_ab': 'arrow_repeat_1_24_regular', 'sync': 'arrow_sync_24_regular',
    'phone': 'phone_24_regular', 'open': 'open_24_regular', 'warning': 'warning_24_regular', 'book': 'book_open_24_regular', 'compare': 'position_backward_24_regular', 'edit': 'edit_24_regular',
}
MIRRORED = {'back', 'forward', 'list', 'file'}   # follow the reading direction; play marks never do

def fetch(item):
    name, icon = item
    try: return name, icon, urllib.request.urlopen(CDN + icon + '.svg', timeout=30).read().decode()
    except Exception as e: return name, icon, e

def main():
    OUT.mkdir(parents=True, exist_ok=True); bad = []
    with cf.ThreadPoolExecutor(16) as pool:
        for name, icon, svg in pool.map(fetch, ICONS.items()):
            if isinstance(svg, Exception): bad.append(f'{name}: {icon} {svg}'); continue
            w = re.search(r'viewBox="0 0 (\d+) (\d+)"', svg).group(1)
            paths = ''.join(f'    <path android:fillColor="#FFFFFFFF" android:pathData="{d}" />\n' for d in re.findall(r'<path[^>]*? d="([^"]+)"', svg))
            mirror = ' android:autoMirrored="true"' if name in MIRRORED else ''
            (OUT / f'ic_{name}.xml').write_text(f'<vector xmlns:android="http://schemas.android.com/apk/res/android" android:width="24dp" android:height="24dp"'
                f' android:viewportWidth="{w}" android:viewportHeight="{w}"{mirror}>\n{paths}</vector>\n', encoding='utf8')
    print(len(ICONS) - len(bad), 'icons;', 'missing:', *bad, sep='\n')
main()
