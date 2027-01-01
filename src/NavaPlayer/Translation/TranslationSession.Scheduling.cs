using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using NavaPlayer.Services;
using NavaPlayer.Subtitles;

namespace NavaPlayer.Translation;

/// <summary>Which lines are translated when: ahead of playback, around seeks, within rate limits.</summary>
public sealed partial class TranslationSession
{
    // ------------------------------------------------------------------ scheduling

    private List<TranslationUnit> NextBatch(Func<TranslationUnit, bool> want, int maxUnits, int maxChars, double? windowAhead)
    {
        lock (_gate)
        {
            double pos = _position;
            int startIdx = _units.FindIndex(u => u.End >= pos - 2);
            if (startIdx < 0) startIdx = _units.Count;
            var order = Enumerable.Range(startIdx, _units.Count - startIdx);
            if (windowAhead == null) order = order.Concat(Enumerable.Range(0, startIdx));
            var batch = new List<TranslationUnit>();
            int chars = 0;
            foreach (var i in order)
            {
                var u = _units[i];
                if (windowAhead != null && u.Start > pos + windowAhead) break;
                if (!want(u))
                {
                    if (batch.Count > 0 && windowAhead == null) continue;
                    continue;
                }
                if (batch.Count > 0 && (chars + u.Source.Length > maxChars || batch.Count >= maxUnits)) break;
                // keep batches contiguous so neighbouring lines give each other context
                if (batch.Count > 0 && u.Index != batch[^1].Index + 1 && batch.Count >= Math.Min(maxUnits, 4)) break;
                batch.Add(u);
                chars += u.Source.Length;
            }
            return batch;
        }
    }

    private async Task GoogleLoop(bool draftOnly, CancellationToken ct)
    {
        int failures = 0, outage = 0;
        while (!ct.IsCancellationRequested)
        {
            var batch = _live
                ? NextBatch(u => (u.Fa == null || u.Stale) && !u.GoogleTried && Settled(u), GoogleBatch, GoogleTranslator.MaxCharsPerRequest, LiveWindowAhead)
                : NextBatch(u => u.Fa == null && !u.GoogleTried, GoogleBatch, GoogleTranslator.MaxCharsPerRequest,
                    draftOnly ? DraftWindowAhead : null);
            if (batch.Count == 0)
            {
                if (_live) { await WaitWake(TimeSpan.FromMilliseconds(300), ct); continue; }
                if (!draftOnly) { Finish(); return; }
                bool allDone;
                lock (_gate) allDone = _units.All(u => u.Fa != null);
                if (allDone) return;
                await WaitWake(TimeSpan.FromSeconds(3), ct);
                continue;
            }
            try
            {
                var sent = batch.Select(u => u.Source).ToList();
                var tr = await GoogleTranslator.TranslateAsync(sent.Select(s => s.Replace('\n', ' ')).ToList(), _sourceLang, Target.Code, ct);
                ct.ThrowIfCancellationRequested();
                TakeGoogle(batch, sent, tr);
                failures = outage = 0;
                _out = false;
                QueueSave();
                ReportProgress();
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception ex) when (GoogleTranslator.IsOutage(ex))
            {
                // nothing is wrong with the lines: they wait until the site can be reached again
                if (outage == 0) Log.Warn("google translate not reachable: " + ex.Message);
                if (++outage >= 2 && (!_useGemini || _geminiStopped)) ReportOutage(); // with Gemini at work, its own loop knows whether the connection is gone
                try { await Net.WaitToRetryAsync(outage - 1, ct); } catch (OperationCanceledException) { return; }
            }
            catch (Exception ex)
            {
                Log.Warn("google translate failed: " + ex.Message);
                try
                {
                    if (++failures < 3) { await Task.Delay(TimeSpan.FromSeconds(1.5 * failures * Net.TestPace), ct); continue; }
                    // one line spoils the whole request: each on its own, so that only that one stays untranslated
                    failures = 0;
                    await GoogleOneByOne(batch, ct);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
                catch (Exception again) { Log.Warn("google translate stopped: " + again.Message); } // the connection went meanwhile: the loop waits for it
            }
        }
    }

    private void TakeGoogle(List<TranslationUnit> batch, List<string> sent, string[] tr)
    {
        lock (_gate)
        {
            for (int i = 0; i < batch.Count; i++)
            {
                if (batch[i].Source != sent[i]) continue; // the live line changed meanwhile: translated again
                batch[i].GoogleTried = true;
                if (batch[i].Fa != null && !batch[i].Draft && !batch[i].Stale) continue; // Gemini got there first
                batch[i].Fa = TargetLanguage.Normalize(tr[i], Target);
                batch[i].Engine = "google";
                batch[i].Draft = _useGemini && !_geminiStopped;
                batch[i].Stale = false;
            }
        }
    }

    private async Task GoogleOneByOne(List<TranslationUnit> batch, CancellationToken ct)
    {
        foreach (var u in batch)
        {
            if (u.GoogleTried) continue;
            string source = u.Source;
            try { TakeGoogle([u], [source], await GoogleTranslator.TranslateAsync([source.Replace('\n', ' ')], _sourceLang, Target.Code, ct)); }
            catch (Exception ex) when (!GoogleTranslator.IsOutage(ex)) { u.GoogleTried = true; }
        }
        QueueSave();
        ReportProgress();
    }

    /// <summary>Nothing can be translated until the connection is back; the message about it stays until then.</summary>
    private volatile bool _out;

    private void ReportOutage()
    {
        _out = true;
        SetStatus(L.T("ترجمه‌گر در دسترس نیست (اینترنت یا فیلترشکن را بررسی کنید). بقیهٔ ترجمه بعد از وصل شدن خودکار ادامه پیدا می‌کند.",
            "The translator can't be reached (check the internet or your VPN). The rest continues by itself once the connection is back."), Progress, true);
    }

    /// <summary>
    /// Gemini could not be reached: is it only Gemini, or the whole connection? Asked with one of the lines that
    /// would go to Google next anyway.
    /// </summary>
    private async Task<bool> GoogleOutToo(TranslationUnit line, CancellationToken ct)
    {
        try
        {
            await GoogleTranslator.TranslateAsync([line.Source.Replace('\n', ' ')], _sourceLang, Target.Code, ct);
            return false;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested) { return GoogleTranslator.IsOutage(ex); }
    }

    private async Task GeminiLoop(CancellationToken ct)
    {
        if (_units.Count > 40 && _glossaryTask == null)
            _glossaryTask = Task.Run(() => BuildGlossary(ct), ct);

        bool first = true;
        int consecutiveFailures = 0, outage = 0;
        while (!ct.IsCancellationRequested)
        {
            if (!first && _glossaryTask != null && !_glossaryTask.IsCompleted)
            {
                SetStatus(L.T("ساخت واژه‌نامهٔ ویدیو برای یکدستی ترجمه…", "Building the video's glossary for consistent translation…"), Progress, false);
                await Task.WhenAny(_glossaryTask, Task.Delay(25000, ct));
            }

            var batch = NextBatch(u => (u.Fa == null || u.Draft) && u.GeminiAttempts < 2,
                first ? GeminiFirstBatch : GeminiBatch, 9000, null);
            if (batch.Count == 0) { Finish(); return; }
            first = false;

            try
            {
                lock (_gate)
                {
                    int s = batch[0].Index, e = batch[^1].Index;
                    _ctx.PrevContext = string.Join("\n", _units.Skip(Math.Max(0, s - 3)).Take(Math.Min(3, s))
                        .Select(u => u.Fa != null && !u.Draft ? $"{u.Source} → {u.Fa}" : u.Source));
                    _ctx.NextContext = string.Join("\n", _units.Skip(e + 1).Take(2).Select(u => u.Source));
                }
                ReportProgress(L.T("ترجمه با ", "Translating with ") + GeminiTranslator.LastEngine);
                var tr = await GeminiTranslator.TranslateAsync(batch.Select(u => u.Source).ToList(), _ctx, ct);
                lock (_gate)
                {
                    for (int i = 0; i < batch.Count; i++)
                    {
                        batch[i].GeminiAttempts++;
                        if (tr[i] != null) { batch[i].Fa = tr[i]; batch[i].Draft = false; batch[i].Engine = "gemini"; }
                    }
                }
                consecutiveFailures = outage = 0;
                _out = false;
                QueueSave();
                ReportProgress();
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (GeminiException ex) when (ex.Fatal)
            {
                Log.Warn("gemini stopped: " + ex.Message);
                StopGemini(ex.Message, ct);
                return;
            }
            catch (Exception ex)
            {
                Log.Warn("gemini batch failed: " + ex.Message);
                if (ex is GeminiException { Kind: GeminiErrorKind.Network } or HttpRequestException or OperationCanceledException)
                {
                    // the whole connection is down: wait for it, rather than give Gemini up for the rest of the film
                    try
                    {
                        if (await GoogleOutToo(batch[0], ct))
                        {
                            ReportOutage();
                            await Net.WaitToRetryAsync(outage++, ct);
                            continue;
                        }
                    }
                    catch (OperationCanceledException) { return; }
                }
                foreach (var u in batch) u.GeminiAttempts++;
                if (++consecutiveFailures >= 3)
                {
                    StopGemini(ex.Message, ct);
                    return;
                }
                await Task.Delay(2000 * consecutiveFailures, ct);
            }
        }
    }

    /// <summary>
    /// Live: lines go to Gemini in small batches with the lines around them as context. A batch is sent
    /// when its first line is due within <see cref="GeminiLiveLead"/> seconds (lines are read ahead of
    /// playback, so usually several share a request), and requests are spaced: the free quota counts them.
    /// </summary>
    private async Task GeminiLiveLoop(CancellationToken ct)
    {
        int failures = 0;
        long lastCall = -GeminiLiveGapMs;
        while (!ct.IsCancellationRequested)
        {
            if (GeminiTranslator.TextBlocked)
            {
                // today's free quota is used up: Google lines are final until it resets, then Gemini again
                if (!_geminiStopped)
                {
                    _geminiStopped = true;
                    lock (_gate) foreach (var u in _units) u.Draft = false;
                    ReportProgress();
                }
                await Task.Delay(30000, ct);
                continue;
            }
            if (_geminiStopped)
            {
                _geminiStopped = false;
                ReportProgress();
            }

            int count;
            lock (_gate) count = _units.Count;
            if (_glossaryTask == null && count >= 30)
                _glossaryTask = Task.Run(() => BuildGlossary(ct), ct); // the programme's terms, once enough has been said

            var batch = NextBatch(u => (u.Fa == null || u.Draft || u.Stale) && u.GeminiAttempts < 2 && u.End > _position - 1 && Settled(u),
                GeminiLiveBatch, 4000, LiveWindowAhead);
            if (batch.Count == 0) { await WaitWake(TimeSpan.FromMilliseconds(400), ct); continue; }
            double due = batch[0].Start - _position;
            if (batch.Count < GeminiLiveBatch && due > GeminiLiveLead)
            {
                await WaitWake(TimeSpan.FromMilliseconds(Math.Clamp((due - GeminiLiveLead) * 1000, 100, 800)), ct);
                continue;
            }
            long gap = Environment.TickCount64 - lastCall;
            if (gap < GeminiLiveGapMs)
            {
                await Task.Delay((int)Math.Min(GeminiLiveGapMs - gap, 400), ct);
                continue; // pick again: more lines may have arrived to share the request
            }
            lastCall = Environment.TickCount64;

            var sent = batch.Select(u => u.Source).ToList();
            try
            {
                lock (_gate)
                {
                    int s = batch[0].Index, e = batch[^1].Index;
                    _ctx.PrevContext = string.Join("\n", _units.Skip(Math.Max(0, s - 4)).Take(Math.Min(4, s))
                        .Select(u => u.Fa != null && !u.Draft ? $"{u.Source.Replace('\n', ' ')} → {u.Fa}" : u.Source.Replace('\n', ' ')));
                    _ctx.NextContext = string.Join("\n", _units.Skip(e + 1).Take(2).Select(u => u.Source.Replace('\n', ' ')));
                }
                var tr = await GeminiTranslator.TranslateAsync(sent, _ctx, ct);
                lock (_gate)
                {
                    for (int i = 0; i < batch.Count; i++)
                    {
                        if (batch[i].Source != sent[i]) continue; // changed meanwhile: translated again
                        batch[i].GeminiAttempts++;
                        if (tr[i] == null) continue;
                        batch[i].Fa = tr[i];
                        batch[i].Draft = false;
                        batch[i].Stale = false;
                        batch[i].Engine = "gemini";
                    }
                }
                failures = 0;
                ReportProgress();
            }
            catch (OperationCanceledException) { return; }
            catch (GeminiException ex) when (ex.Kind == GeminiErrorKind.QuotaExhausted)
            {
                Log.Info("gemini: " + ex.Message); // the loop waits for the quota (IsBlocked)
                lock (_gate) foreach (var u in batch) u.GeminiAttempts = 0;
            }
            catch (GeminiException ex) when (ex.Fatal)
            {
                Log.Warn("gemini stopped: " + ex.Message);
                StopGemini(ex.Message, ct);
                return;
            }
            catch (Exception ex)
            {
                Log.Warn("gemini live batch failed: " + ex.Message);
                lock (_gate) foreach (var u in batch) u.GeminiAttempts++;
                if (++failures >= 3)
                {
                    // a live programme goes on for hours: rest a while on Google, then try Gemini again
                    SetStatus(L.T("Gemini موقتاً پاسخ نمی‌دهد — زیرنویس با گوگل ادامه دارد و کمی بعد دوباره امتحان می‌شود", "Gemini isn't responding for now — subtitles continue with Google and it'll be retried shortly"), 1, true);
                    await Task.Delay(45000, ct);
                    failures = 0;
                    ReportProgress();
                }
                else await Task.Delay(1500 * failures, ct);
            }
        }
    }

    /// <summary>Gemini can't continue (no key, quota…): keep the viewer covered with Google.</summary>
    private void StopGemini(string reason, CancellationToken ct)
    {
        _geminiStopped = true;
        _out = false;
        lock (_gate) foreach (var u in _units) if (u.Draft) u.Draft = false;
        if (GeminiTranslator.TextBlocked) ReportProgress(); // used-up quota: Google carries on, nothing is wrong
        else SetStatus(reason + L.T(" — ادامه با ترجمهٔ گوگل", " — continuing with Google translation"), Progress, true);
        if (_mode == "gemini" && !_live) _ = Task.Run(() => GoogleLoop(draftOnly: false, ct), ct);
        else _wake.Release();
    }

    private async Task BuildGlossary(CancellationToken ct)
    {
        try
        {
            List<string> sources;
            lock (_gate) sources = _units.Select(u => u.Source).ToList();
            var lines = new List<string>();
            int step = Math.Max(1, sources.Count / 220);
            for (int i = 0; i < sources.Count && lines.Count < 220; i += step) lines.Add(sources[i].Replace('\n', ' '));
            var sample = string.Join("\n", lines);
            await GeminiTranslator.BuildGlossaryAsync(sample.Length > 11000 ? sample[..11000] : sample, _ctx, ct);
            ct.ThrowIfCancellationRequested();
            Log.Info($"glossary ready: topic={_ctx.Topic} register={_ctx.Register} terms={_ctx.Glossary.Count}");
            if (_memory != null)
            {
                _memory.Learn(_ctx, _customTerms);
                _memory.Save();
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Log.Warn("glossary failed: " + ex.Message); }
    }

    private async Task WaitWake(TimeSpan timeout, CancellationToken ct)
    {
        try { await _wake.WaitAsync(timeout, ct); } catch (OperationCanceledException) { }
    }

    private void Finish()
    {
        bool done;
        int left;
        lock (_gate)
        {
            done = _units.All(u => u.Fa != null && !u.Draft);
            left = _units.Count(u => u.Fa == null);
        }
        if (!done)
        {
            ReportProgress();
            // nothing is under way any more: "97 %" would look as if it were still working
            if (left > 0 && (_geminiStopped || !_useGemini))
                SetStatus(L.T($"ترجمه آماده است، جز {Fa.Num(left)} سطر که مترجم نپذیرفت", left == 1 ? "The translation is ready, except for 1 line the translator refused" : $"The translation is ready, except for {left} lines the translator refused"), Progress, false);
            return;
        }
        IsComplete = true;
        bool anyGoogle;
        lock (_gate) anyGoogle = _units.Any(u => u.Engine == "google");
        var engine = anyGoogle ? L.T("گوگل", "Google") : GeminiTranslator.LastEngine;
        if (!_useGemini && _mode != "google")
            SetStatus(L.T("ترجمهٔ زیرنویس (گوگل) آماده است — برای ترجمهٔ روان‌تر، کلید رایگان Gemini را در تنظیمات وارد کنید", "Translated subtitles (Google) are ready — for a more fluent translation, enter a free Gemini key in Settings"), 1, false);
        else if (_geminiStopped && GeminiTranslator.TextBlocked)
            SetStatus(L.T($"ترجمهٔ زیرنویس ({engine}) آماده است — ", $"Translated subtitles ({engine}) are ready — ") + GeminiTranslator.QuotaNote, 1, false);
        else if (!StatusIsError)
            SetStatus(L.T($"ترجمهٔ زیرنویس ({engine}) آماده است ✓", $"Translated subtitles ({engine}) are ready ✓"), 1, false);
        QueueSave();
    }

    private void ReportProgress(string? label = null)
    {
        if (_out) return;
        if (_live)
        {
            bool quotaOut = _useGemini && _geminiStopped && GeminiTranslator.TextBlocked;
            if (StatusIsError && _geminiStopped && !quotaOut) { Changed?.Invoke(); return; }
            int lines;
            lock (_gate) lines = _units.Count(u => u.Fa != null);
            if (lines == 0 && SourceLooksBroken)
            {
                SetStatus(L.T("زیرنویس این شبکه دادهٔ خراب و بی‌معنی است (مثل @V@C…) و ترجمه‌شدنی نیست", "This channel's captions are corrupt, meaningless data (like @V@C…) and can't be translated"), 1, true);
                return;
            }
            string engine = _useGemini && !_geminiStopped ? GeminiTranslator.LastEngine : L.T("گوگل", "Google");
            if (Hears)
            {
                string spoken = Speech.SpeechPacks.NameOf(_heardLanguage), count = Fa.Digits(lines.ToString());
                SetStatus(_heardLanguage == null ? L.T("در حال گوش دادن برای شناختن زبان گفتار…", "Listening, to find out which language is spoken…")
                    : TargetLanguage.Matches(_heardLanguage) ? L.T($"زیرنویس از روی صدا ({spoken})، {count} جمله", $"Subtitles from the sound ({spoken}) · {count} sentences")
                    : L.T($"زیرنویس از روی صدا ({spoken})، ترجمه با {engine}، {count} جمله", $"Subtitles from the sound ({spoken}) · translated with {engine} · {count} sentences")
                      + (quotaOut ? " — " + GeminiTranslator.QuotaNote : ""), 1, false);
                return;
            }
            string live = lines == 0
                ? L.T($"ترجمهٔ زندهٔ زیرنویس با {engine} — منتظر نخستین جمله…", $"Live caption translation with {engine} — waiting for the first sentence…")
                : L.T($"ترجمهٔ زندهٔ زیرنویس با {engine}، {Fa.Digits(lines.ToString())} جمله", $"Live caption translation with {engine} · {Fa.Digits(lines.ToString())} sentences");
            if (!_useGemini && _mode != "google") live += L.T(" — برای ترجمهٔ روان‌تر، کلید رایگان Gemini را در تنظیمات وارد کنید", " — for a more fluent translation, enter a free Gemini key in Settings");
            if (quotaOut) live += " — " + GeminiTranslator.QuotaNote;
            SetStatus(live, 1, false);
            return;
        }
        int total, finals, drafts;
        lock (_gate)
        {
            total = _units.Count;
            finals = _units.Count(u => u.Fa != null && !u.Draft);
            drafts = _units.Count(u => u.Fa != null && u.Draft);
        }
        double p = total == 0 ? 1 : (double)finals / total;
        bool quota = _useGemini && _geminiStopped && GeminiTranslator.TextBlocked;
        if (StatusIsError && _geminiStopped && !quota)
        {
            Progress = p;
            Changed?.Invoke();
            return;
        }
        string text = quota ? L.T($"ترجمه با گوگل… {Fa.Percent(p)} — {GeminiTranslator.QuotaNote}", $"Translating with Google… {Fa.Percent(p)} — {GeminiTranslator.QuotaNote}") : (_useGemini ? _mode : "google") switch
        {
            "google" => L.T($"ترجمه با گوگل… {Fa.Percent(p)}", $"Translating with Google… {Fa.Percent(p)}"),
            "gemini" => $"{label ?? L.T("ترجمه با ", "Translating with ") + GeminiTranslator.LastEngine}… {Fa.Percent(p)}",
            _ => drafts > 0 || finals < total
                ? L.T($"پیش‌نویس فوری گوگل، بازنویسی با {GeminiTranslator.LastEngine} {Fa.Percent(p)}", $"Instant Google draft · rewriting with {GeminiTranslator.LastEngine} {Fa.Percent(p)}")
                : L.T($"ترجمه با {GeminiTranslator.LastEngine}… {Fa.Percent(p)}", $"Translating with {GeminiTranslator.LastEngine}… {Fa.Percent(p)}"),
        };
        SetStatus(text, p, false);
    }

    private void SetStatus(string text, double progress, bool error)
    {
        StatusText = text;
        StatusIsError = error;
        Progress = progress;
        Changed?.Invoke();
    }
}
