package nava.player.playback

import android.content.Context
import android.opengl.EGL14
import android.opengl.EGLConfig
import android.opengl.GLES30
import android.os.Build
import androidx.core.content.edit
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import nava.player.core.Note
import java.nio.ByteBuffer
import java.nio.ByteOrder

/**
 * What the graphics chip of this phone can do, tried once and remembered until the phone's own software changes.
 *
 * [signed]: whether it keeps numbers below nought between two passes. The neural networks live on them. A chip that cannot store them cuts
 * them off, and the picture comes out covered with a grid: that was the pattern "More detail" showed on some phones.
 * [speed]: texture samples in a second, measured with a shader like those that work on the films.
 */
data class Gpu(val name: String, val signed: Boolean, val speed: Double) {
    companion object {
        /** Until it was looked at: neither trusted with a network nor thought weak. */
        val UNKNOWN = Gpu("", false, 2.5e9)
        private val once = Mutex()

        suspend fun look(context: Context): Gpu = once.withLock {
            val kept = context.getSharedPreferences("graphics", Context.MODE_PRIVATE); val stamp = "2:" + Build.FINGERPRINT
            if (kept.getString("of", "") == stamp) return Gpu(kept.getString("name", "") ?: "", kept.getBoolean("signed", false), kept.getFloat("speed", 0f).toDouble())
            val g = withContext(Dispatchers.Default) { runCatching { measure() }.onFailure { Note.w("Nava.gpu", "look: ${it.message}") }.getOrNull() } ?: return UNKNOWN
            Note.i("Nava.gpu", "${g.name}: signed=${g.signed} speed=${"%.1f".format(java.util.Locale.ROOT, g.speed / 1e9)}")
            kept.edit { clear(); putString("of", stamp); putString("name", g.name); putBoolean("signed", g.signed); putFloat("speed", g.speed.toFloat()) }
            g
        }

        fun refused(context: Context) = context.getSharedPreferences("graphics", Context.MODE_PRIVATE).edit { putBoolean("signed", false) }

        private fun measure(): Gpu {
            val d = EGL14.eglGetDisplay(EGL14.EGL_DEFAULT_DISPLAY); val v = IntArray(2); check(EGL14.eglInitialize(d, v, 0, v, 1)) { "no display" }
            val configs = arrayOfNulls<EGLConfig>(1); val n = IntArray(1)
            EGL14.eglChooseConfig(d, intArrayOf(EGL14.EGL_RENDERABLE_TYPE, 0x40, EGL14.EGL_SURFACE_TYPE, EGL14.EGL_PBUFFER_BIT, EGL14.EGL_RED_SIZE, 8, EGL14.EGL_GREEN_SIZE, 8, EGL14.EGL_BLUE_SIZE, 8, EGL14.EGL_NONE), 0, configs, 0, 1, n, 0); check(n[0] > 0) { "no config" }
            val c = EGL14.eglCreateContext(d, configs[0], EGL14.EGL_NO_CONTEXT, intArrayOf(EGL14.EGL_CONTEXT_CLIENT_VERSION, 3, EGL14.EGL_NONE), 0); check(c != EGL14.EGL_NO_CONTEXT) { "no context" }
            val s = EGL14.eglCreatePbufferSurface(d, configs[0], intArrayOf(EGL14.EGL_WIDTH, 16, EGL14.EGL_HEIGHT, 16, EGL14.EGL_NONE), 0)
            try {
                check(EGL14.eglMakeCurrent(d, s, s, c)) { "not current" }
                val name = GLES30.glGetString(GLES30.GL_RENDERER) ?: ""
                return Gpu(name, signed(), speed())
            } finally { EGL14.eglMakeCurrent(d, EGL14.EGL_NO_SURFACE, EGL14.EGL_NO_SURFACE, EGL14.EGL_NO_CONTEXT); EGL14.eglDestroySurface(d, s); EGL14.eglDestroyContext(d, c); EGL14.eglReleaseThread() }
        }

        private fun texture(inner: Int, w: Int, h: Int, type: Int, data: ByteBuffer?): Int {
            val t = IntArray(1); GLES30.glGenTextures(1, t, 0); GLES30.glBindTexture(GLES30.GL_TEXTURE_2D, t[0])
            GLES30.glTexImage2D(GLES30.GL_TEXTURE_2D, 0, inner, w, h, 0, GLES30.GL_RGBA, type, data)
            for ((k, x) in listOf(GLES30.GL_TEXTURE_MIN_FILTER to GLES30.GL_LINEAR, GLES30.GL_TEXTURE_MAG_FILTER to GLES30.GL_LINEAR, GLES30.GL_TEXTURE_WRAP_S to GLES30.GL_CLAMP_TO_EDGE, GLES30.GL_TEXTURE_WRAP_T to GLES30.GL_CLAMP_TO_EDGE)) GLES30.glTexParameteri(GLES30.GL_TEXTURE_2D, k, x)
            return t[0]
        }
        private fun target(texture: Int): Boolean {
            val f = IntArray(1); GLES30.glGenFramebuffers(1, f, 0); GLES30.glBindFramebuffer(GLES30.GL_FRAMEBUFFER, f[0])
            GLES30.glFramebufferTexture2D(GLES30.GL_FRAMEBUFFER, GLES30.GL_COLOR_ATTACHMENT0, GLES30.GL_TEXTURE_2D, texture, 0)
            return GLES30.glCheckFramebufferStatus(GLES30.GL_FRAMEBUFFER) == GLES30.GL_FRAMEBUFFER_COMPLETE
        }
        private fun program(fragment: String): Int {
            fun one(type: Int, text: String): Int { val x = GLES30.glCreateShader(type); GLES30.glShaderSource(x, text); GLES30.glCompileShader(x); val ok = IntArray(1); GLES30.glGetShaderiv(x, GLES30.GL_COMPILE_STATUS, ok, 0); check(ok[0] != 0) { GLES30.glGetShaderInfoLog(x).orEmpty() }; return x }
            val p = GLES30.glCreateProgram()
            GLES30.glAttachShader(p, one(GLES30.GL_VERTEX_SHADER, "#version 300 es\nout vec2 at; void main() { vec2 p = vec2(float((gl_VertexID & 1) << 2), float((gl_VertexID & 2) << 1)); at = p * 0.5; gl_Position = vec4(p - 1.0, 0.0, 1.0); }"))
            GLES30.glAttachShader(p, one(GLES30.GL_FRAGMENT_SHADER, "#version 300 es\nprecision highp float; in vec2 at; out vec4 o; uniform sampler2D s;\n$fragment")); GLES30.glLinkProgram(p); GLES30.glUseProgram(p); return p
        }
        private fun point(type: Int): FloatArray {
            if (type == GLES30.GL_FLOAT) { val b = ByteBuffer.allocateDirect(16).order(ByteOrder.nativeOrder()); GLES30.glReadPixels(0, 0, 1, 1, GLES30.GL_RGBA, GLES30.GL_FLOAT, b); return FloatArray(4) { b.getFloat(it * 4) } }
            val b = ByteBuffer.allocateDirect(4); GLES30.glReadPixels(0, 0, 1, 1, GLES30.GL_RGBA, GLES30.GL_UNSIGNED_BYTE, b); return FloatArray(4) { (b[it].toInt() and 255) / 255f }
        }

        /** Writes -0.75 in one pass and reads it in the next, like two layers of a network. */
        private fun signed(): Boolean {
            while (GLES30.glGetError() != GLES30.GL_NO_ERROR) Unit
            val half = texture(GLES30.GL_RGBA16F, 8, 8, GLES30.GL_HALF_FLOAT, null); if (!target(half)) return false
            GLES30.glViewport(0, 0, 8, 8); program("void main() { o = vec4(-0.75, 2.5, -at.x - 0.25, 1.0); }"); GLES30.glDrawArrays(GLES30.GL_TRIANGLES, 0, 3)
            val out = texture(GLES30.GL_RGBA8, 8, 8, GLES30.GL_UNSIGNED_BYTE, null); if (!target(out)) return false
            GLES30.glBindTexture(GLES30.GL_TEXTURE_2D, half); program("void main() { vec4 v = texture(s, at); o = vec4(-v.r, v.g / 5.0, -v.b, 1.0); }"); GLES30.glDrawArrays(GLES30.GL_TRIANGLES, 0, 3)
            val p = point(GLES30.GL_UNSIGNED_BYTE); return GLES30.glGetError() == GLES30.GL_NO_ERROR && kotlin.math.abs(p[0] - 0.75f) < 0.02f && kotlin.math.abs(p[1] - 0.5f) < 0.02f && p[2] > 0.2f
        }

        private fun speed(): Double {
            val w = 1280; val h = 720; val noise = ByteBuffer.allocateDirect(w * h * 4); val r = java.util.Random(7); val line = ByteArray(w * 4)
            repeat(h) { r.nextBytes(line); noise.put(line) }; noise.rewind()
            val film = texture(GLES30.GL_RGBA8, w, h, GLES30.GL_UNSIGNED_BYTE, noise); val out = texture(GLES30.GL_RGBA8, w, h, GLES30.GL_UNSIGNED_BYTE, null); check(target(out)) { "no target" }
            GLES30.glViewport(0, 0, w, h); GLES30.glBindTexture(GLES30.GL_TEXTURE_2D, film)
            // sixteen samples weighed by how alike they are: the work of Clean.glsl
            program("void main() { vec2 q = 1.0 / vec2(textureSize(s, 0)); vec3 c = texture(s, at).rgb, sum = c; float all = 1.0; for (int i = 0; i < 16; i++) { vec2 k = vec2(float(i & 3) - 1.5, float(i >> 2) - 1.5); vec3 n = texture(s, at + k * q).rgb, d = n - c; float w = exp(-dot(d, d) * 30.0); sum += n * w; all += w; } o = vec4(sum / all, 1.0); }")
            GLES30.glDrawArrays(GLES30.GL_TRIANGLES, 0, 3); point(GLES30.GL_UNSIGNED_BYTE)
            // the chip wakes up slowly: the best of the later rounds counts
            var best = 0.0; val end = System.nanoTime() + 220_000_000L; var times = 2
            while (System.nanoTime() < end) {
                val from = System.nanoTime(); repeat(times) { GLES30.glDrawArrays(GLES30.GL_TRIANGLES, 0, 3) }; point(GLES30.GL_UNSIGNED_BYTE)
                val took = (System.nanoTime() - from) / 1e9; best = maxOf(best, 17.0 * w * h * times / took); if (took < 0.012 && times < 64) times *= 2
            }
            return best
        }
    }
}
