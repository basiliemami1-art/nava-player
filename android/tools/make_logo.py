"""Echo, the owner's icon (see DESIGN.md), as Android drawables: launcher layers, the splash animation, the notification mark.
The shapes are those of Controls/LogoMark.xaml in the Windows app.   python tools/make_logo.py"""
import pathlib
RES = pathlib.Path(__file__).parent.parent / 'app/src/main/res'
NS = 'xmlns:android="http://schemas.android.com/apk/res/android" xmlns:aapt="http://schemas.android.com/aapt"'
RINGS = [
    ('M34,81.18 A46,46 0 0 1 102.34,40.97 L186.62,87.79 A46,46 0 0 1 186.62,168.21 L102.34,215.03 A46,46 0 0 1 34,174.82 Z', '#3148D8', '#101A5C', (34, 35, 210, 221)),
    ('M53.44,91.18 A36,36 0 0 1 106.92,59.71 L173.19,96.53 A36,36 0 0 1 173.19,159.47 L106.92,196.29 A36,36 0 0 1 53.44,164.82 Z', '#2F86F5', '#2340C8', (53, 55, 192, 201)),
    ('M72.88,99.49 A25,25 0 0 1 110.02,77.63 L161.34,106.15 A25,25 0 0 1 161.34,149.85 L110.02,178.37 A25,25 0 0 1 72.88,156.51 Z', '#4FF0DA', '#27A6EA', (73, 74, 175, 182)),
    ('M93.04,105.39 A12,12 0 0 1 110.87,94.90 L151.56,117.51 A12,12 0 0 1 151.56,138.49 L110.87,161.10 A12,12 0 0 1 93.04,150.61 Z', '#FFFFFF', '#E2FBFF', (93, 93, 158, 163)),
]
CX, CY = 122, 128          # the centre of the mark: the rings grow from here

def ring(i, name=False):
    d, a, b, (x0, y0, x1, y1) = RINGS[i]
    g = f'<path android:pathData="{d}"><aapt:attr name="android:fillColor"><gradient android:type="linear" android:startX="{x0}" android:startY="{y0}" android:endX="{x0 + .6 * (x1 - x0):.0f}" android:endY="{y1}"><item android:offset="0" android:color="{a}"/><item android:offset="1" android:color="{b}"/></gradient></aapt:attr></path>'
    edge = '' if i == 3 else f'<path android:pathData="{d}" android:strokeWidth="1.8"><aapt:attr name="android:strokeColor"><gradient android:type="linear" android:startX="0" android:startY="{y0}" android:endX="0" android:endY="{y1}"><item android:offset="0" android:color="#BFFFFFFF"/><item android:offset="0.5" android:color="#1FFFFFFF"/><item android:offset="1" android:color="#0FFFFFFF"/></gradient></aapt:attr></path>'
    return (f'<group android:name="ring{i}" android:pivotX="{CX}" android:pivotY="{CY}">' if name else '<group>') + g + edge + '</group>'

def vector(size, body): return f'<vector {NS} android:width="{size}dp" android:height="{size}dp" android:viewportWidth="{size}" android:viewportHeight="{size}">{body}</vector>\n'
def placed(size, height, body, extra=''):
    k = height / 186; return f'<group android:scaleX="{k:.4f}" android:scaleY="{k:.4f}" android:translateX="{size / 2 - k * CX:.2f}" android:translateY="{size / 2 - k * CY:.2f}"{extra}>{body}</group>'
def write(path, text): p = RES / path; p.parent.mkdir(parents=True, exist_ok=True); p.write_text(text, encoding='utf8')

write('drawable/ic_launcher_foreground.xml', vector(108, placed(108, 50, ''.join(ring(i) for i in range(4)))))
write('drawable/ic_launcher_background.xml', vector(108, '<path android:pathData="M0,0h108v108h-108z"><aapt:attr name="android:fillColor"><gradient android:type="linear" android:startX="0" android:startY="0" android:endX="59" android:endY="108"><item android:offset="0" android:color="#1B2A6E"/><item android:offset="0.6" android:color="#0D1440"/><item android:offset="1" android:color="#070C22"/></gradient></aapt:attr></path>'))
mono = ''.join(f'<path android:fillColor="#FFFFFFFF" android:fillAlpha="{a}" android:pathData="{RINGS[i][0]}"/>' for i, a in ((0, .28), (1, .38), (3, 1)))
write('drawable/ic_launcher_monochrome.xml', vector(108, placed(108, 50, mono)))
write('drawable/ic_notification.xml', vector(24, placed(24, 21, ''.join(f'<path android:fillColor="#FFFFFFFF" android:fillAlpha="{a}" android:pathData="{RINGS[i][0]}"/>' for i, a in ((0, .4), (3, 1))))))
write('mipmap-anydpi/ic_launcher.xml', '<adaptive-icon xmlns:android="http://schemas.android.com/apk/res/android"><background android:drawable="@drawable/ic_launcher_background"/><foreground android:drawable="@drawable/ic_launcher_foreground"/><monochrome android:drawable="@drawable/ic_launcher_monochrome"/></adaptive-icon>\n')

# splash: the play mark arrives first, then sends out its rings. The system masks a 288 dp picture to a circle of 192 dp.
def anim(i, prop, a, b, start, ms): return f'<objectAnimator android:propertyName="{prop}" android:valueFrom="{a}" android:valueTo="{b}" android:startOffset="{start}" android:duration="{ms}" android:valueType="floatType" android:interpolator="@android:interpolator/fast_out_slow_in"/>'
targets = ''
for i, (frm, start) in enumerate(((.42, 190), (.52, 120), (.55, 60), (.3, 0))):
    targets += f'<target android:name="ring{i}"><aapt:attr name="android:animation"><set>{anim(i, "scaleX", frm, 1, start, 520)}{anim(i, "scaleY", frm, 1, start, 520)}</set></aapt:attr></target>'
write('drawable/splash_echo.xml', f'<animated-vector {NS}><aapt:attr name="android:drawable">{vector(288, placed(288, 132, "".join(ring(i, True) for i in range(4)))).strip()}</aapt:attr>{targets}</animated-vector>\n')
print('done')
