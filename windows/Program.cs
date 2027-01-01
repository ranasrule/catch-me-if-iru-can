using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

namespace CatChase
{
    // ===========================================================================
    //  Audio: WASAPI loopback capture + music-vs-movie classifier (drives dancing)
    // ===========================================================================
    // ---- audio session interfaces: tells us WHICH app is making the sound ---------------
    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionManager2
    {
        [PreserveSig] int GetAudioSessionControl(IntPtr AudioSessionGuid, int StreamFlags, out IntPtr SessionControl);
        [PreserveSig] int GetSimpleAudioVolume(IntPtr AudioSessionGuid, int StreamFlags, out IntPtr AudioVolume);
        [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator SessionEnum);
        [PreserveSig] int RegisterSessionNotification(IntPtr SessionNotification);
        [PreserveSig] int UnregisterSessionNotification(IntPtr SessionNotification);
        [PreserveSig] int RegisterDuckNotification(IntPtr sessionID, IntPtr duckNotification);
        [PreserveSig] int UnregisterDuckNotification(IntPtr duckNotification);
    }
    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionEnumerator
    {
        [PreserveSig] int GetCount(out int SessionCount);
        [PreserveSig] int GetSession(int SessionIndex, out IAudioSessionControl SessionControl);
    }
    [ComImport, Guid("F4B1A599-7266-4319-A8CA-E70ACB11E8CD"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionControl
    {
        [PreserveSig] int GetState(out int pRetVal);
        [PreserveSig] int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
        [PreserveSig] int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string Value, IntPtr EventContext);
        [PreserveSig] int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
        [PreserveSig] int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string Value, IntPtr EventContext);
        [PreserveSig] int GetGroupingParam(out Guid pRetVal);
        [PreserveSig] int SetGroupingParam(ref Guid Override, IntPtr EventContext);
        [PreserveSig] int RegisterAudioSessionNotification(IntPtr NewNotifications);
        [PreserveSig] int UnregisterAudioSessionNotification(IntPtr NewNotifications);
    }
    [ComImport, Guid("BF4482FE-C9D0-4A87-BCB6-D16AE0D4C2E1"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionControl2
    {
        [PreserveSig] int GetState(out int pRetVal);
        [PreserveSig] int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
        [PreserveSig] int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string Value, IntPtr EventContext);
        [PreserveSig] int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
        [PreserveSig] int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string Value, IntPtr EventContext);
        [PreserveSig] int GetGroupingParam(out Guid pRetVal);
        [PreserveSig] int SetGroupingParam(ref Guid Override, IntPtr EventContext);
        [PreserveSig] int RegisterAudioSessionNotification(IntPtr NewNotifications);
        [PreserveSig] int UnregisterAudioSessionNotification(IntPtr NewNotifications);
        [PreserveSig] int GetSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
        [PreserveSig] int GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
        [PreserveSig] int GetProcessId(out int pRetVal);
        [PreserveSig] int IsSystemSoundsSession();
        [PreserveSig] int SetDuckingPreference(bool optOut);
    }

    public static class IruAudio
    {
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumeratorComObject { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceEnumerator
        {
            int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
            int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice endpoint);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDevice
        {
            int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
        }

        [ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioClient
        {
            int Initialize(int shareMode, int streamFlags, long hnsBufferDuration, long hnsPeriodicity, IntPtr format, IntPtr audioSessionGuid);
            int GetBufferSize(out int numBufferFrames);
            int GetStreamLatency(out long latency);
            int GetCurrentPadding(out int numPaddingFrames);
            int IsFormatSupported(int shareMode, IntPtr format, out IntPtr closestMatch);
            int GetMixFormat(out IntPtr deviceFormat);
            int GetDevicePeriod(out long defaultDevicePeriod, out long minimumDevicePeriod);
            int Start();
            int Stop();
            int Reset();
            int SetEventHandle(IntPtr eventHandle);
            int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
        }

        [ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioCaptureClient
        {
            int GetBuffer(out IntPtr data, out int numFrames, out int flags, out long devicePosition, out long qpcPosition);
            int ReleaseBuffer(int numFramesRead);
            int GetNextPacketSize(out int numFramesInNextPacket);
        }

        public static volatile bool Enabled = true;
        public static float Level;        // smoothed loudness 0..1
        public static float Beat;         // transient onset pulse 0..1 (fast attack, ~150 ms decay)
        public static float Db = -90f;
        public static float[] Bars = new float[24];
        public static volatile float Flatness;      // spectral flatness 0..1 (music: tiny, speech/noise: high)
        public static int SampleRate = 48000;
        public static volatile float TickMs = 30f;   // measured spacing of the analysis ticks

        static bool started;
        static int newFrames;
        static float[] ring = new float[2048];
        static int ringPos, fill, rate = 48000, chans = 2, bits = 32, tag = 3;
        static float[] fftRe = new float[1024], fftIm = new float[1024];
        static float agcRef = -90f;
        static float baseline;
        static DateTime lastLog = DateTime.MinValue;
        static void Log(string s)
        {
            try { if (!File.Exists(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "debug.flag"))) return; File.AppendAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "audio.log"), DateTime.Now.ToString("HH:mm:ss.fff ") + s + "\r\n"); } catch { }
        }

        public static void Start()
        {
            if (started) return;
            started = true;
            Thread t = new Thread(new ThreadStart(Loop));
            t.IsBackground = true;
            t.Start();
        }

        static void Loop()
        {
            try
            {
                IMMDeviceEnumerator en = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
                IMMDevice dev;
                if (en.GetDefaultAudioEndpoint(0, 0, out dev) != 0) { Log("no endpoint"); return; }
                Log("endpoint ok");
                Guid iid = typeof(IAudioClient).GUID;
                object o;
                if (dev.Activate(ref iid, 23, IntPtr.Zero, out o) != 0) { Log("activate failed"); return; }
                Log("activated");
                IAudioClient ac = (IAudioClient)o;
                IntPtr fmt;
                if (ac.GetMixFormat(out fmt) != 0) return;
                tag = Marshal.ReadInt16(fmt);
                chans = Math.Max(1, (int)Marshal.ReadInt16(fmt, 2));
                rate = Marshal.ReadInt32(fmt, 4);
                bits = Marshal.ReadInt16(fmt, 14);
                SampleRate = rate;
                Log("mix tag=" + tag + " ch=" + chans + " rate=" + rate + " bits=" + bits);
                int ihr = ac.Initialize(0, 0x00020000, 10000000, 0, fmt, IntPtr.Zero);   // AUDCLNT_STREAMFLAGS_LOOPBACK
                Log("init hr=" + ihr);
                if (ihr != 0) return;
                Guid cid = typeof(IAudioCaptureClient).GUID;
                object co;
                if (ac.GetService(ref cid, out co) != 0) return;
                IAudioCaptureClient cap = (IAudioCaptureClient)co;
                devKeep = dev;
                int shr = ac.Start();
                Log("start hr=" + shr);
                if (shr != 0) return;
                DateTime next = DateTime.Now;
                while (true)
                {
                    int psize;
                    cap.GetNextPacketSize(out psize);
                    while (psize > 0)
                    {
                        IntPtr data; int frames, flags; long dp, qp;
                        int ghr = cap.GetBuffer(out data, out frames, out flags, out dp, out qp);
                        if (ghr == 0 && frames > 0)
                        {
                            if ((flags & 2) == 0 && data != IntPtr.Zero && (tag == 3 || tag == -2) && bits == 32)
                            {
                                float[] tmp = new float[frames * chans];
                                Marshal.Copy(data, tmp, 0, tmp.Length);
                                for (int i = 0; i < frames; i++)
                                {
                                    float m = 0;
                                    for (int c = 0; c < chans; c++) m += tmp[i * chans + c];
                                    ring[ringPos] = m / chans;
                                    ringPos = (ringPos + 1) % ring.Length;
                                    if (fill < ring.Length) fill++;
                                }
                                newFrames += frames;
                            }
                            cap.ReleaseBuffer(frames);
                        }
                        if (ghr != 0) break;
                        cap.GetNextPacketSize(out psize);
                    }
                    if (DateTime.Now >= next)
                    {
                        next = DateTime.Now.AddMilliseconds(30);
                        Tick();
                    }
                    Thread.Sleep(15);
                }
            }
            catch (Exception ex) { Log("EX " + ex.GetType().Name + ": " + ex.Message); }
        }

        static readonly string[] SrcMusicApps = { "spotify", "music.ui", "applemusic", "itunes", "tidal", "deezer", "foobar2000", "aimp", "winamp", "musicbee", "groove", "qqmusic", "cloudmusic", "kugou", "netease", "audacious", "xmplay", "ytmdesktop" };
        static readonly string[] SrcVideoApps = { "vlc", "mpv", "mpc-hc", "mpc-be", "potplayer", "wmplayer", "video.ui", "mpvnet", "kmplayer", "gomplayer", "plex", "jellyfin" };
        static IMMDevice devKeep;
        static DateTime lastSrcCheck = DateTime.MinValue;

        public static volatile string Source = "";   // "music" / "video" / "" (unknown -> the beat detector decides)
        public static volatile string LastApps = "";  // names of the apps currently producing audio (diagnostics)

        static DateTime lastDiag = DateTime.MinValue;
        static void SourceDiag(string s)
        {
            if (DateTime.Now - lastDiag < TimeSpan.FromSeconds(5)) return;
            lastDiag = DateTime.Now;
            Log("src-diag: " + s);
        }
        static void UpdateSource()
        {
            try
            {
                if (devKeep == null) return;
                Guid iidSM = typeof(IAudioSessionManager2).GUID;
                object o;
                int hr = devKeep.Activate(ref iidSM, 23, IntPtr.Zero, out o);
                if (hr != 0 || o == null) { if ((DateTime.Now.DayOfYear % 1) == 0) { } SourceDiag("activate hr=0x" + hr.ToString("X8")); return; }
                IAudioSessionManager2 sm = (IAudioSessionManager2)o;
                IAudioSessionEnumerator se;
                hr = sm.GetSessionEnumerator(out se);
                if (hr != 0 || se == null) { SourceDiag("GetSessionEnumerator hr=0x" + hr.ToString("X8")); return; }
                int cnt;
                hr = se.GetCount(out cnt);
                if (cnt <= 0) { SourceDiag("count=" + cnt + " hr=0x" + hr.ToString("X8")); return; }
                bool mus = false, vid = false;
                string names = "";
                for (int i = 0; i < cnt; i++)
                {
                    IAudioSessionControl c;
                    if (se.GetSession(i, out c) != 0 || c == null) continue;
                    int st;
                    c.GetState(out st);
                    if (st != 1) continue;                       // 1 = AUDIO_SESSION_STATE_ACTIVE
                    int pid = 0;
                    IntPtr punk = IntPtr.Zero, p2 = IntPtr.Zero;
                    try
                    {
                        punk = Marshal.GetIUnknownForObject(c);
                        Guid gTest = typeof(IAudioSessionControl).GUID;
                        IntPtr pTest;
                        int thr = Marshal.QueryInterface(punk, ref gTest, out pTest);
                        if (pTest != IntPtr.Zero) Marshal.Release(pTest);
                        Guid g2 = new Guid("BF4482FE-C9D0-4A87-BCB6-D16AE0D4C2E1");
                        int qhr = Marshal.QueryInterface(punk, ref g2, out p2);
                        SourceDiag("QI control=0x" + thr.ToString("X8") + " control2=0x" + qhr.ToString("X8"));
                        if (qhr == 0 && p2 != IntPtr.Zero)
                        {
                            IAudioSessionControl2 c2 = (IAudioSessionControl2)Marshal.GetObjectForIUnknown(p2);
                            c2.GetProcessId(out pid);
                        }
                    }
                    catch (Exception pex) { SourceDiag("PI EX " + pex.GetType().Name); pid = 0; }
                    finally { if (p2 != IntPtr.Zero) Marshal.Release(p2); if (punk != IntPtr.Zero) Marshal.Release(punk); }
                    if (pid <= 0) continue;
                    if (pid <= 0) continue;
                    string nm = "";
                    try { nm = Process.GetProcessById(pid).ProcessName.ToLowerInvariant(); } catch { }
                    SourceDiag("session pid=" + pid + " name=" + nm + " state=" + st);
                    if (nm.Length == 0) continue;
                    names += nm + " ";
                    foreach (string m in SrcMusicApps) if (nm.Contains(m)) mus = true;
                    foreach (string v in SrcVideoApps) if (nm.Contains(v)) vid = true;
                }
                string nowSrc = mus ? "music" : (vid ? "video" : "");
                if (nowSrc != Source || names.Length > 0) { LastApps = names.Trim(); }
                if (nowSrc != Source) { Source = nowSrc; Log("source app -> " + (Source == "" ? "(unknown, beat detector decides)" : Source) + "  [" + names.Trim() + "]"); }
                SourceDiag("ok names=[" + names.Trim() + "] -> " + nowSrc);
            }
            catch (Exception ex) { SourceDiag("EX " + ex.GetType().Name + ": " + ex.Message); }
        }

        static DateTime lastTickAt;
        static void Tick()
        {
            if (lastTickAt != default(DateTime)) { float ms = (float)(DateTime.Now - lastTickAt).TotalMilliseconds; if (ms > 5f && ms < 200f) TickMs += (ms - TickMs) * 0.1f; }
            lastTickAt = DateTime.Now;
            if (DateTime.Now - lastSrcCheck > TimeSpan.FromSeconds(1)) { lastSrcCheck = DateTime.Now; UpdateSource(); }
            bool hasData = newFrames > 0;
            if (DateTime.Now - lastLog > TimeSpan.FromSeconds(1)) { lastLog = DateTime.Now; Log("tick data=" + hasData + " newFrames=" + newFrames + " fill=" + fill + " db=" + Db.ToString("F1") + " lvl=" + Level.ToString("F2") + " flux=" + IruMusic.Flux.ToString("F2") + " beat=" + IruMusic.BeatScore.ToString("F2") + " bpm=" + IruMusic.Bpm + " rit=" + IruMusic.Rit.ToString("F2") + " sust=" + IruMusic.Sust.ToString("F2") + " flat=" + IruMusic.Flat.ToString("F3") + " music=" + IruMusic.Music + " src=" + IruAudio.Source + " apps=[" + IruAudio.LastApps + "] fs=" + IruMusic.ctxFullscreen + " mapp=" + IruMusic.ctxMusicApp); }
            newFrames = 0;
            if (!Enabled) { Level = 0f; Db = -90f; IruMusic.OnAudio(0f, Bars, false); return; }
            int n = Math.Min(fill, ring.Length);
            double sum = 0;
            for (int i = 0; i < n; i++) sum += ring[i] * ring[i];
            float rms = n > 0 ? (float)Math.Sqrt(sum / n) : 0f;
            float db = (hasData && rms > 1e-6f) ? (float)(20 * Math.Log10(rms)) : -90f;
            Db = db;
            bool audible = hasData && db > -80f;
            if (audible)
            {
                if (agcRef <= -80f) agcRef = db;
                if (db > agcRef) agcRef += (db - agcRef) * 0.25f;
                else agcRef += (db - agcRef) * 0.003f;
            }
            else agcRef += (-90f - agcRef) * 0.0006f;
            float span = 26f;
            float lv = audible ? (db - (agcRef - span)) / span : 0f;
            if (lv < 0f) lv = 0f;
            if (lv > 1f) lv = 1f;
            if (lv > Level) Level += (lv - Level) * 0.55f;
            else Level += (lv - Level) * 0.16f;
            // transient (beat) envelope: fires when the level jumps above the slow baseline
            float exc = lv - baseline;
            if (exc > 0.06f)
            {
                float b = Math.Min(1f, exc * 2.0f);
                if (b > Beat) Beat = b;
            }
            Beat *= 0.80f;
            baseline += (lv - baseline) * 0.045f;
            if (Level < 0.006f) { Level = 0f; Beat = 0f; IruMusic.OnAudio(0f, Bars, false); return; }
            if (!audible) { IruMusic.OnAudio(Level, Bars, false); return; }
            Spectrum();
            IruMusic.OnAudio(Level, Bars, true);
        }

        static void Spectrum()
        {
            int n = 1024;
            if (fill < n) return;
            for (int i = 0; i < n; i++)
            {
                int idx = (ringPos - n + i + 4096) % ring.Length;
                float w = 0.5f - 0.5f * (float)Math.Cos(2 * Math.PI * i / (n - 1));
                fftRe[i] = ring[idx] * w;
                fftIm[i] = 0f;
            }
            Fft(fftRe, fftIm, n);
            {
                double sumLog = 0, sumP = 0; int cnt = 0;
                for (int b = 1; b < 400 && b < n / 2; b++)
                {
                    double pw = fftRe[b] * fftRe[b] + fftIm[b] * fftIm[b];
                    if (pw < 1e-14) pw = 1e-14;
                    sumLog += Math.Log(pw); sumP += pw; cnt++;
                }
                Flatness = cnt > 0 ? (float)(Math.Exp(sumLog / cnt) / (sumP / cnt)) : 0f;
            }
            int nb = Bars.Length;
            int fullBins = n / 2;
            for (int i = 0; i < nb; i++)
            {
                double f0 = 40.0 * Math.Pow(12000.0 / 40.0, i / (double)nb);
                double f1 = 40.0 * Math.Pow(12000.0 / 40.0, (i + 1) / (double)nb);
                int b0 = Math.Max(1, (int)(f0 * n / rate));
                int b1 = Math.Min(fullBins - 1, Math.Max(b0, (int)(f1 * n / rate)));
                double mx = 0;
                for (int b = b0; b <= b1; b++)
                {
                    double mag = Math.Sqrt(fftRe[b] * fftRe[b] + fftIm[b] * fftIm[b]) / n;
                    if (mag > mx) mx = mag;
                }
                float val = (float)Math.Min(1.0, Math.Sqrt(mx * 6.0));
                if (val > Bars[i]) Bars[i] = val;
                else Bars[i] *= 0.85f;
            }
        }

        static void Fft(float[] re, float[] im, int n)
        {
            int j = 0;
            for (int i = 1; i < n; i++)
            {
                int bit = n >> 1;
                for (; (j & bit) != 0; bit >>= 1) j ^= bit;
                j ^= bit;
                if (i < j) { float t = re[i]; re[i] = re[j]; re[j] = t; t = im[i]; im[i] = im[j]; im[j] = t; }
            }
            for (int len = 2; len <= n; len <<= 1)
            {
                double ang = -2 * Math.PI / len;
                float wr = (float)Math.Cos(ang), wi = (float)Math.Sin(ang);
                for (int i = 0; i < n; i += len)
                {
                    float cr = 1, ci = 0;
                    for (int k = 0; k < len / 2; k++)
                    {
                        int u = i + k, v = i + k + len / 2;
                        float tr = re[v] * cr - im[v] * ci;
                        float ti = re[v] * ci + im[v] * cr;
                        re[v] = re[u] - tr; im[v] = im[u] - ti;
                        re[u] += tr; im[u] += ti;
                        float ncr = cr * wr - ci * wi;
                        ci = cr * wi + ci * wr; cr = ncr;
                    }
                }
            }
        }
    }

    // ---- "is this music or a movie?": beat periodicity of the onset envelope ---------------
    //  music -> steady beat (autocorrelation peak at 55..180 BPM) + sustained loudness
    //  movie  -> speech bursts / explosions: no periodicity, lots of gaps  -> no dancing
    public static class IruMusic
    {
        public static volatile bool Music;
        public static volatile float BeatScore;
        public static volatile float Rit;      // rhythm regularity (peak-interval consistency 0..1)
        public static volatile float Sust;     // fraction of the last ~2.7 s that was loud
        public static volatile float Flux;
        public static volatile float Flat;    // smoothed spectral flatness (tonality)
        public static volatile int Bpm;

        static readonly float[] env = new float[128];
        static int envPos, envFill;
        static readonly float[] prevBars = new float[24];
        static readonly float[] lvlHist = new float[90];
        static int lvlPos, lvlFill;
        static int ticks;
        static DateTime lastMusic = DateTime.MinValue;
        static float bestSmooth;

        public static void OnAudio(float level, float[] bars, bool audible)
        {
            float flux = 0f;
            if (audible)
            {
                for (int i = 0; i < bars.Length; i++)
                {
                    float d = bars[i] - prevBars[i];
                    if (d > 0f) flux += d;
                }
            }
            for (int i = 0; i < bars.Length; i++) prevBars[i] = bars[i];
            Flux += (flux - Flux) * 0.4f;
            Flat += (IruAudio.Flatness - Flat) * 0.10f;
            env[envPos] = flux; envPos = (envPos + 1) % env.Length; if (envFill < env.Length) envFill++;
            lvlHist[lvlPos] = audible ? level : 0f; lvlPos = (lvlPos + 1) % lvlHist.Length; if (lvlFill < lvlHist.Length) lvlFill++;
            ticks++;
            if (ticks % 4 != 0) { Decay(); return; }

            int n = envFill;
            if (n < 45) { BeatScore = 0f; Bpm = 0; Music = false; return; }
            double m = 0;
            for (int i = 0; i < n; i++) m += env[i];
            m /= n;
            double var = 0;
            for (int i = 0; i < n; i++) { double d = env[i] - m; var += d * d; }
            float best = 0f; int bestLag = 0;
            if (var > 1e-7)
            {
                double tsec = Math.Max(0.01, IruAudio.TickMs / 1000.0);
                int lagLo = Math.Max(6, (int)Math.Floor(0.333 / tsec));   // 180 BPM
                int lagHi = Math.Min(n - 12, (int)Math.Ceiling(1.10 / tsec));   // 55 BPM
                for (int lag = lagLo; lag <= lagHi; lag++)
                {
                    double r = 0; int cnt = 0;
                    for (int i = 0; i + lag < n; i++) { r += (env[i] - m) * (env[i + lag] - m); cnt++; }
                    if (cnt < 10) break;
                    r = (r / cnt) / (var / n);
                    if (r > best) { best = (float)r; bestLag = lag; }
                }
            }
            bestSmooth += (best - bestSmooth) * 0.55f;
            BeatScore = bestSmooth;
            double tsecB = Math.Max(0.01, IruAudio.TickMs / 1000.0);
            Bpm = bestLag > 0 ? (int)Math.Round(60.0 / (bestLag * tsecB)) : 0;
            float sust = 0f;
            for (int i = 0; i < lvlFill; i++) if (lvlHist[i] > 0.12f) sust += 1f;
            sust /= Math.Max(1, lvlFill);
            Sust = sust;
            // rhythm regularity: are the onset peaks evenly spaced? (music: yes; speech / explosions: no)
            float[] o = new float[n];
            for (int i = 0; i < n; i++) o[i] = env[(envPos - n + i + env.Length * 2) % env.Length];
            double sd = Math.Sqrt(var / n);
            float[] sm = new float[n];
            for (int i = 0; i < n; i++) sm[i] = (o[i] + (i > 0 ? o[i - 1] : o[i]) + (i + 1 < n ? o[i + 1] : o[i])) / 3f;
            float th = (float)(m + 0.45 * sd);
            List<int> peaks = new List<int>();
            int lastPk = -100;
            for (int i = 1; i + 1 < n; i++)
                if (sm[i] > sm[i - 1] && sm[i] >= sm[i + 1] && sm[i] > th && i - lastPk >= 6) { peaks.Add(i); lastPk = i; }
            double rit = 0;
            if (peaks.Count >= 4)
            {
                int k = peaks.Count - 1;
                double mi = 0;
                for (int j = 0; j < k; j++) mi += peaks[j + 1] - peaks[j];
                mi /= k;
                double v = 0;
                for (int j = 0; j < k; j++) { double d = (peaks[j + 1] - peaks[j]) - mi; v += d * d; }
                v /= k;
                double cv = Math.Sqrt(v) / Math.Max(1e-6, mi);
                rit = Math.Max(0, 1.0 - cv / 0.28);
            }
            Rit += ((float)rit - Rit) * 0.5f;
            UpdateContext();
            string srcKind = IruAudio.Source;
            bool musicNow = audible && sust >= 0.55f && best >= 0.22f && Flux >= 0.04f && Flat <= 0.040f;   // beat + continuous sound + TONAL spectrum (flatness: music is pure-toned, speech/noise is not)
            if (srcKind == "music") musicNow = audible;        // a music player is playing -> always music
            else if (srcKind == "video") musicNow = false;     // a video player -> never dance
            if (!musicNow && audible && sust >= 0.35f && ctxMusicApp && !ctxFullscreen) musicNow = true;   // a music app is open in the background -> likely music
            if (musicNow) { Music = true; lastMusic = DateTime.Now; }
            else Decay();
        }


        // ---- cheap context checks: fullscreen video -> never dance; a music app running -> more likely music ----
        [StructLayout(LayoutKind.Sequential)] struct RECTS { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] struct MONINF { public int cbSize; public RECTS rcMonitor, rcWork; public int dwFlags; }
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hWnd, out RECTS r);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr hWnd, int flags);
        [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr hMon, ref MONINF mi);
        static readonly string[] MusicProcs = { "spotify", "Music.UI", "AppleMusic", "iTunes", "TIDAL", "Deezer", "foobar2000", "AIMP", "winamp", "MusicBee", "Groove", "audacious" };
        static DateTime lastCtx = DateTime.MinValue;
        public static volatile bool ctxFullscreen, ctxMusicApp;

        static bool IsFullscreenForeground()
        {
            try
            {
                IntPtr h = GetForegroundWindow();
                if (h == IntPtr.Zero) return false;
                RECTS r;
                if (!GetWindowRect(h, out r)) return false;
                IntPtr mon = MonitorFromWindow(h, 2);
                if (mon == IntPtr.Zero) return false;
                MONINF mi = new MONINF();
                mi.cbSize = Marshal.SizeOf(typeof(MONINF));
                if (!GetMonitorInfo(mon, ref mi)) return false;
                return r.Left <= mi.rcMonitor.Left && r.Top <= mi.rcMonitor.Top && r.Right >= mi.rcMonitor.Right && r.Bottom >= mi.rcMonitor.Bottom;
            }
            catch { return false; }
        }
        static bool MusicAppRunning()
        {
            try
            {
                Process[] ps = Process.GetProcesses();
                foreach (Process p in ps)
                {
                    try
                    {
                        string n = p.ProcessName;
                        foreach (string m in MusicProcs) if (string.Equals(n, m, StringComparison.OrdinalIgnoreCase)) return true;
                    }
                    catch { }
                }
            }
            catch { }
            return false;
        }
        static void UpdateContext()
        {
            if (DateTime.Now - lastCtx < TimeSpan.FromSeconds(1)) return;
            lastCtx = DateTime.Now;
            ctxFullscreen = IsFullscreenForeground();
            ctxMusicApp = MusicAppRunning();
        }

        static void Decay()
        {
            if (Music && (DateTime.Now - lastMusic).TotalSeconds > 4.0) Music = false;
        }
    }

    static class Program
    {
        static Mutex mutex;

        [STAThread]
        static void Main(string[] args)
        {
            if (args.Length >= 2 && args[0] == "--settings-shot")
            {
                Application.EnableVisualStyles();
                SettingsForm sf = new SettingsForm();
                sf.CatHeight = 80; sf.SpeedPct = 100; sf.Playful = true; sf.AutoStart = false; sf.PausedCat = false;
                sf.StartPosition = FormStartPosition.Manual;
                sf.Location = new Point(0, 0);
                sf.Show();
                Application.DoEvents();
                using (Bitmap b = new Bitmap(sf.Width, sf.Height))
                {
                    sf.DrawToBitmap(b, new Rectangle(0, 0, sf.Width, sf.Height));
                    b.Save(args[1], ImageFormat.Png);
                }
                sf.Close();
                return;
            }
            bool created;
            mutex = new Mutex(true, "IruPet_SingleInstance_v1", out created);
            if (!created) return;
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += delegate(object s, ThreadExceptionEventArgs e)
            {
                try { File.AppendAllText(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Iru", "error.log"),
                    DateTime.Now.ToString() + " " + e.Exception.ToString() + "\r\n"); } catch { }
            };
            Application.EnableVisualStyles();
            Application.Run(new PetForm());
        }
    }

    public class PetSettings
    {
        public int catHeight = 80;   // sprite height in px (default)
        public int speedPct = 100;    // 40..250
        public int napAfterSec = 40;  // cursor still for this long -> she curls up asleep
        public bool desktopOnly = false; // true = draw only on the desktop (behind all windows)
        public bool danceToMusic = true;   // dance when the beat detector hears music (stays still for movie audio)
        public bool paused = false;
        public bool playful = true;   // paw swipes while sitting
        public bool antics = true;    // stalk, zoomies, nap, tail chase, purr
    }

    class PetForm : Form
    {
        // ---- Win32 ----
        [StructLayout(LayoutKind.Sequential)] struct POINT { public int x; public int y; }
        [StructLayout(LayoutKind.Sequential)] struct SIZE { public int cx; public int cy; }
        [StructLayout(LayoutKind.Sequential, Pack = 1)] struct BLENDFUNCTION { public byte BlendOp; public byte BlendFlags; public byte SourceConstantAlpha; public byte AlphaFormat; }
        [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize, IntPtr hdcSrc, ref POINT pptSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hWnd);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr hdc);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr hdc);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr hdc, IntPtr hObject);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr hObject);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vKey);

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x00080000 | 0x00000020 | 0x00000080 | 0x08000000; // LAYERED | TRANSPARENT | TOOLWINDOW | NOACTIVATE
                return cp;
            }
        }
        protected override bool ShowWithoutActivation { get { return true; } }

        // ---- state ----
        string exeDir, settingsPath;
        PetSettings S;
        Image[] runR = new Image[4], runL = new Image[4];
        Image sitR, sitL;
        Image[] groomR = new Image[4], groomL = new Image[4];
        Image swipeR, swipeL;
        Image[] crouchR = new Image[4], crouchL = new Image[4];
        Image sleepR, sleepL;
        Image[] bellyR = new Image[4], bellyL = new Image[4];
        Image[] sniffR = new Image[4], sniffL = new Image[4];
        Image[] scratchR = new Image[4];   // standing up, facing the screen, scratching
        Image[] stretchR = new Image[4], stretchL = new Image[4];
        Image[] danceR = new Image[6], danceL = new Image[6];   // moonwalk, spin, tiptoe, anti-gravity lean
        Image[] top = new Image[4];   // top-down view, nose pointing up the image
        static readonly int[] runOrder = { 0, 3, 1, 2 };    // extended -> landing -> gathered -> push-off
        static readonly int[] groomOrder = { 1, 2, 0, 3 };  // head-up -> tongue out -> contact -> lick
        bool useTop = false;
        Bitmap frame; Graphics gBuf;
        int W, H, dw, dh, padL, padR, padT, padB;
        float cx, cy;            // cat centre (sprite bottom-centre = px, py)
        float vx, vy;
        int dir = 1;
        const float STOP_D = 26f, GO_D = 78f;
        bool sitting = true;
        double sitT = 0;         // seconds spent sitting
        double runPhase = 0;     // run cycle time
        int runFrame = 0;
        double swipeT = -1;      // >=0 while swiping (seconds)
        double angDeg = 0;       // smoothed aim angle (degrees, atan2 space) toward the cursor
        double aimDeg = 0;       // instantaneous aim angle toward the cursor
        float uxs = 1f, uys = 0f; // unit vector cat centre -> cursor
        bool grooming = false;    // sitting and licking a paw
        double groomT = 0;        // seconds in the current groom
        double groomAnim = 0;     // lick animation clock
        double nextGroomAt = 3.5; // sitT at which the next groom starts
        double groomLen = 0;      // extra seconds for this groom (2.6 .. 4.8 s total)
        double cursorStillT = 0; Point lastCur; bool lastCurInit = false;
        bool stalking = false; double stalkT = 0, stalkClock = 0, stalkCool = 0;
        bool napping = false; double napAnim = 0; double napCool = 0;
        bool dancing = false; double danceT = 0;   // dancing to music
        float spinPivot = 0f;   // rotation centre for the one-toe spin (the toe, bottom of the sprite)
        float spinSqx = 1f;     // horizontal squeeze for the vertical-axis spin (|cos| of the turn)
        bool spinActive = false;   // spinning now -> draw motion-blur ghosts
        double spinTheta = 0;      // current angle of the spin (radians)
        bool bellyUp = false; double bellyT = 0;
        bool sniffing = false; double sniffT = 0;
        bool scratching = false; double scratchT = 0; float lastDist = 999f;
        double stretching = -1;   // >= 0 while waking stretch plays (seconds)
        bool zooming = false; double zoomX = 0, zoomY = 0; int zoomDirX = 1, zoomPasses = 0; double zoomSpeedMul = 1.0;
        double purrUntil = -1, hoverT = 0;
        double swipeCool = 0;
        Random rnd = new Random();
        Stopwatch sw = new Stopwatch();
        System.Windows.Forms.Timer tick;
        double lastTick, lastRender;
        NotifyIcon tray;
        ContextMenuStrip menu;
        bool traySetUp = false;
        Rectangle vs0;
        bool bottomMode = false;
        const int WM_WINDOWPOSCHANGING = 0x0046;
        [StructLayout(LayoutKind.Sequential)] struct WINDOWPOS { public IntPtr hwnd, hwndInsertAfter; public int x, y, cx, cy; public uint flags; }
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

        protected override void WndProc(ref Message m)
        {
            if (bottomMode && m.Msg == WM_WINDOWPOSCHANGING && m.LParam != IntPtr.Zero)
            {
                WINDOWPOS wp = (WINDOWPOS)Marshal.PtrToStructure(m.LParam, typeof(WINDOWPOS));
                wp.hwndInsertAfter = (IntPtr)1; // HWND_BOTTOM
                Marshal.StructureToPtr(wp, m.LParam, false);
            }
            base.WndProc(ref m);
        }

        void ApplyTopMode()
        {
            bottomMode = S.desktopOnly;
            if (S.desktopOnly)
            {
                TopMost = false;
                try { SetWindowPos(Handle, (IntPtr)1, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0004 | 0x0010 | 0x0040); } catch { }
            }
            else
            {
                TopMost = true;
                try { SetWindowPos(Handle, (IntPtr)(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0004 | 0x0010); } catch { }
            }
        }
        bool debugOn = false;
        double lastDebug = 0;

        public PetForm()
        {
            exeDir = AppDomain.CurrentDomain.BaseDirectory;
            // portable settings.json next to the exe if one exists, otherwise per-user %LOCALAPPDATA%\CatChase
            settingsPath = Path.Combine(exeDir, "settings.json");
            if (!File.Exists(settingsPath))
            {
                settingsPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Iru", "settings.json");
                try { Directory.CreateDirectory(Path.GetDirectoryName(settingsPath)); } catch { }
            }
            LoadSettings();

            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            AutoScaleMode = AutoScaleMode.None;
            Text = "Iru";
            BuildSprites();
            Size = new Size(W, H);
            Location = new Point(-2000, -2000);
        }

        // ---------- settings ----------
        void LoadSettings()
        {
            S = new PetSettings();
            try
            {
                if (File.Exists(settingsPath))
                {
                    JavaScriptSerializer js = new JavaScriptSerializer();
                    Dictionary<string, object> d = js.Deserialize<Dictionary<string, object>>(File.ReadAllText(settingsPath));
                    if (d != null)
                    {
                        if (d.ContainsKey("catHeight")) S.catHeight = ClampInt(Convert.ToInt32(d["catHeight"]), 40, 400);
                        if (d.ContainsKey("speedPct")) S.speedPct = ClampInt(Convert.ToInt32(d["speedPct"]), 30, 300);
                        if (d.ContainsKey("napAfterSec")) S.napAfterSec = ClampInt(Convert.ToInt32(d["napAfterSec"]), 5, 3600);
                        if (d.ContainsKey("paused")) S.paused = Convert.ToBoolean(d["paused"]);
                        if (d.ContainsKey("playful")) S.playful = Convert.ToBoolean(d["playful"]);
                        if (d.ContainsKey("antics")) S.antics = Convert.ToBoolean(d["antics"]);
                        if (d.ContainsKey("desktopOnly")) S.desktopOnly = Convert.ToBoolean(d["desktopOnly"]);
                        if (d.ContainsKey("danceToMusic")) S.danceToMusic = Convert.ToBoolean(d["danceToMusic"]);
                    }
                }
            }
            catch { }
        }
        static int ClampInt(int v, int lo, int hi) { return v < lo ? lo : (v > hi ? hi : v); }

        void SaveSettings()
        {
            try
            {
                JavaScriptSerializer js = new JavaScriptSerializer();
                Dictionary<string, object> d = new Dictionary<string, object>();
                d["catHeight"] = S.catHeight;
                d["speedPct"] = S.speedPct;
                d["napAfterSec"] = S.napAfterSec;
                d["paused"] = S.paused;
                d["playful"] = S.playful;
                d["antics"] = S.antics;
                d["desktopOnly"] = S.desktopOnly;
                d["danceToMusic"] = S.danceToMusic;
                File.WriteAllText(settingsPath, js.Serialize(d));
            }
            catch { }
        }

        // ---------- sprites ----------
        Image LoadSprite(string name)
        {
            // single-file build: all sprites are embedded in the exe as manifest resources
            try
            {
                using (Stream st = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
                {
                    if (st != null)
                    {
                        using (Image tmpImg = Image.FromStream(st)) return new Bitmap(tmpImg);
                    }
                }
            }
            catch { }
            // fallback: a loose png next to the exe (lets the sprites be overridden)
            string p = Path.Combine(exeDir, name);
            if (!File.Exists(p)) return null;
            using (FileStream fs = new FileStream(p, FileMode.Open, FileAccess.Read))
            using (Image tmp = Image.FromStream(fs))
            {
                return new Bitmap(tmp);
            }
        }
        static Image Mirror(Image src)
        {
            if (src == null) return null;
            Bitmap b = new Bitmap(src.Width, src.Height, PixelFormat.Format32bppPArgb);
            using (Graphics g = Graphics.FromImage(b))
            {
                g.Clear(Color.Transparent);
                g.DrawImage(src, new Rectangle(0, 0, src.Width, src.Height), 0, 0, src.Width, src.Height, GraphicsUnit.Pixel);
                b.RotateFlip(RotateFlipType.RotateNoneFlipX);
            }
            return b;
        }

        void BuildSprites()
        {
            Image r0 = LoadSprite("cat_run.png");
            Image r1 = LoadSprite("cat_run2.png");
            Image r2 = LoadSprite("cat_run3.png");
            Image r3 = LoadSprite("cat_run4.png");
            Image s0 = LoadSprite("cat_sit.png");
            if (s0 == null) s0 = r0;
            if (r0 == null) { MessageBox.Show("cat_run.png / cat_sit.png missing next to the exe."); Application.Exit(); return; }
            if (r1 == null) r1 = r0;
            if (r2 == null) r2 = r1;
            if (r3 == null) r3 = r0;
            Image g0 = LoadSprite("cat_groom.png");
            if (g0 == null) g0 = s0;
            Image g1 = LoadSprite("cat_groom2.png"); if (g1 == null) g1 = g0;
            Image g2 = LoadSprite("cat_groom3.png"); if (g2 == null) g2 = g0;
            Image g3 = LoadSprite("cat_groom4.png"); if (g3 == null) g3 = g1;
            Image sw0 = LoadSprite("cat_swipe.png");
            if (sw0 == null) sw0 = s0;
            Image cr0 = LoadSprite("cat_crouch.png"); if (cr0 == null) cr0 = s0;
            Image cr1 = LoadSprite("cat_crouch2.png"); if (cr1 == null) cr1 = cr0;
            Image cr2 = LoadSprite("cat_crouch3.png"); if (cr2 == null) cr2 = cr0;
            Image cr3 = LoadSprite("cat_crouch4.png"); if (cr3 == null) cr3 = cr1;
            Image slp = LoadSprite("cat_sleep.png"); if (slp == null) slp = s0;
            Image bl0 = LoadSprite("cat_belly.png"); if (bl0 == null) bl0 = s0;
            Image bl1 = LoadSprite("cat_belly2.png"); if (bl1 == null) bl1 = bl0;
            Image bl2 = LoadSprite("cat_belly3.png"); if (bl2 == null) bl2 = bl0;
            Image bl3 = LoadSprite("cat_belly4.png"); if (bl3 == null) bl3 = bl1;
            Image sn0 = LoadSprite("cat_sniff.png"); if (sn0 == null) sn0 = s0;
            Image sn1 = LoadSprite("cat_sniff2.png"); if (sn1 == null) sn1 = sn0;
            Image sn2 = LoadSprite("cat_sniff3.png"); if (sn2 == null) sn2 = sn0;
            Image sn3 = LoadSprite("cat_sniff4.png"); if (sn3 == null) sn3 = sn1;
            Image sr0 = LoadSprite("cat_scratch.png"); if (sr0 == null) sr0 = s0;
            Image sr1 = LoadSprite("cat_scratch2.png"); if (sr1 == null) sr1 = sr0;
            Image sr2 = LoadSprite("cat_scratch3.png"); if (sr2 == null) sr2 = sr0;
            Image sr3 = LoadSprite("cat_scratch4.png"); if (sr3 == null) sr3 = sr1;
            Image str0 = LoadSprite("cat_stretch.png"); if (str0 == null) str0 = s0;
            Image str1 = LoadSprite("cat_stretch2.png"); if (str1 == null) str1 = str0;
            Image str2 = LoadSprite("cat_stretch3.png"); if (str2 == null) str2 = str0;
            Image str3 = LoadSprite("cat_stretch4.png"); if (str3 == null) str3 = str1;
            Image tp0 = LoadSprite("cat_top.png");
            if (tp0 == null) tp0 = r0;
            Image tp1 = LoadSprite("cat_top2.png"); if (tp1 == null) tp1 = tp0;
            Image tp2 = LoadSprite("cat_top3.png"); if (tp2 == null) tp2 = tp1;
            Image tp3 = LoadSprite("cat_top4.png"); if (tp3 == null) tp3 = tp0;

            // scale so sprite heights = S.catHeight
            int ch = S.catHeight;
            Image[] rawRun = { r0, r1, r2, r3 };
            // 4-frame gallop cycle; per-frame heights chosen to match her sitting size
            double[] runH = { 0.72, 0.92, 0.72, 0.88 };
            for (int i = 0; i < 4; i++)
            {
                int h = (int)Math.Round(ch * runH[i]);
                int w = (int)Math.Round(rawRun[i].Width * (double)h / rawRun[i].Height);
                runR[i] = ScaleImg(rawRun[i], w, h);
                runL[i] = Mirror(runR[i]);
            }
            int sh = ch, swd = (int)Math.Round(s0.Width * (double)ch / s0.Height * 0.80);
            sitR = ScaleImg(s0, swd, sh);
            sitL = Mirror(sitR);
            Image[] rawGroom = { g0, g1, g2, g3 };
            for (int i = 0; i < 4; i++)
            {
                int gwd = (int)Math.Round(rawGroom[i].Width * (double)ch / rawGroom[i].Height * 0.80);
                groomR[i] = ScaleImg(rawGroom[i], gwd, sh);
                groomL[i] = Mirror(groomR[i]);
            }
            int sww = (int)Math.Round(sw0.Width * (double)ch / sw0.Height * 0.80);
            swipeR = ScaleImg(sw0, sww, sh);
            swipeL = Mirror(swipeR);
            Image[] rawCrouch = { cr0, cr1, cr2, cr3 };
            for (int i = 0; i < 4; i++)
            {
                Image src = rawCrouch[i];
                int chh = (int)Math.Round(ch * 0.72);
                int cww = (int)Math.Round(src.Width * (double)chh / src.Height);
                crouchR[i] = ScaleImg(src, cww, chh);
                crouchL[i] = Mirror(crouchR[i]);
            }
            int slh = (int)Math.Round(ch * 0.60);   // curled-up ball: about half her sitting height
            sleepR = ScaleImg(slp, (int)Math.Round(slp.Width * (double)slh / slp.Height), slh);
            sleepL = Mirror(sleepR);
            Image[] rawBelly = { bl0, bl1, bl2, bl3 };
            for (int i = 0; i < 4; i++)
            {
                Image src = rawBelly[i];
                int blh = (int)Math.Round(ch * 0.80);
                bellyR[i] = ScaleImg(src, (int)Math.Round(src.Width * (double)blh / src.Height), blh);
                bellyL[i] = Mirror(bellyR[i]);
            }
            Image[] rawSniff = { sn0, sn1, sn2, sn3 };
            for (int i = 0; i < 4; i++)
            {
                Image src = rawSniff[i];
                sniffR[i] = ScaleImg(src, (int)Math.Round(src.Width * (double)ch / src.Height * 0.80), ch);
                sniffL[i] = Mirror(sniffR[i]);
            }
            Image[] rawScratch = { sr0, sr1, sr2, sr3 };
            for (int i = 0; i < 4; i++)
            {
                Image src = rawScratch[i];
                scratchR[i] = ScaleImg(src, (int)Math.Round(src.Width * (double)ch / src.Height * 0.88), ch);
            }
            Image[] rawStretch = { str0, str1, str2, str3 };
            for (int i = 0; i < 4; i++)
            {
                Image src = rawStretch[i];
                int sth = (int)Math.Round(ch * 0.78);
                stretchR[i] = ScaleImg(src, (int)Math.Round(src.Width * (double)sth / src.Height), sth);
                stretchL[i] = Mirror(stretchR[i]);
            }
            Image[] rawDance = { LoadSprite("cat_dance.png"), LoadSprite("cat_dance2.png"), LoadSprite("cat_dance3.png"), LoadSprite("cat_dance4.png"), LoadSprite("cat_dance5.png"), LoadSprite("cat_dance6.png") };
            for (int i = 0; i < 6; i++)
            {
                Image src = rawDance[i];
                if (src == null) src = s0;
                danceR[i] = ScaleImg(src, (int)Math.Round(src.Width * (double)ch / src.Height * 0.96), ch);
                danceL[i] = Mirror(danceR[i]);
            }

            dh = ch;
            dw = Math.Max(Math.Max(Math.Max(Math.Max(Math.Max(runR[0].Width, runR[1].Width), runR[2].Width), runR[3].Width), sitR.Width), groomR[0].Width);
            dw = Math.Max(dw, Math.Max(Math.Max(crouchR[0].Width, crouchR[1].Width), Math.Max(sleepR.Width, Math.Max(stretchR[0].Width, Math.Max(swipeR.Width, Math.Max(Math.Max(bellyR[0].Width, sniffR[0].Width), scratchR[0].Width))))));
            int topLen = (int)Math.Round(ch * 1.55);   // nose-to-tail from above: sized to read the same as the sitting/side sprites
            Image[] rawTop = { tp0, tp1, tp2, tp3 };
            for (int i = 0; i < 4; i++)
            {
                Image src = rawTop[i];
                int tw2 = (int)Math.Round(src.Width * (double)topLen / src.Height * 0.80);
                top[i] = ScaleImg(src, tw2, topLen);
            }
            int diag = (int)Math.Ceiling(Math.Sqrt(dw * dw + dh * dh));
            for (int i = 0; i < 4; i++)
            {
                int dt = (int)Math.Ceiling(Math.Sqrt(top[i].Width * top[i].Width + top[i].Height * top[i].Height));
                if (dt > diag) diag = dt;
            }
            W = diag + 20;
            H = diag + 20;
            if (frame != null) frame.Dispose();
            frame = new Bitmap(W, H, PixelFormat.Format32bppPArgb);
            gBuf = Graphics.FromImage(frame);
            gBuf.SmoothingMode = SmoothingMode.AntiAlias;
            gBuf.InterpolationMode = InterpolationMode.HighQualityBicubic;
            gBuf.PixelOffsetMode = PixelOffsetMode.HighQuality;
            gBuf.CompositingQuality = CompositingQuality.HighQuality;
        }
        static Image ScaleImg(Image src, int w, int h)
        {
            Bitmap b = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
            using (Graphics g = Graphics.FromImage(b))
            {
                g.Clear(Color.Transparent);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.CompositingQuality = CompositingQuality.HighQuality;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(src, 0, 0, w, h);
            }
            return b;
        }

        // ---------- tray ----------
        Icon MakeTrayIcon()
        {
            Bitmap b = new Bitmap(32, 32, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(b))
            {
                g.Clear(Color.Transparent);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                Image s = sitR != null ? sitR : runR[0];
                double sc = 30.0 / s.Height;
                int w = (int)Math.Round(s.Width * sc), h = 30;
                g.DrawImage(s, (32 - w) / 2, 1, w, h);
            }
            IntPtr hIcon = b.GetHicon();
            Icon ic = (Icon)Icon.FromHandle(hIcon).Clone();
            DestroyIcon(hIcon);
            return ic;
        }
        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr hIcon);

        void BuildMenu()
        {
            menu = new ContextMenuStrip();
            menu.Items.Clear();
            ToolStripMenuItem miSettings = new ToolStripMenuItem("Settings...", null, delegate { ShowSettings(); });
            menu.Items.Add(miSettings);
            menu.Items.Add(new ToolStripSeparator());
            ToolStripMenuItem miPause = new ToolStripMenuItem(S.paused ? "Resume cat" : "Pause cat");
            miPause.Click += delegate { S.paused = !S.paused; SaveSettings(); BuildMenu(); if (!S.paused) { lastTick = sw.Elapsed.TotalSeconds; } };
            menu.Items.Add(miPause);

            ToolStripMenuItem miSize = new ToolStripMenuItem("Size");
            int[] sizes = { 80, 115, 150, 200 };
            string[] names = { "Small", "Normal", "Large", "Huge" };
            for (int i = 0; i < sizes.Length; i++)
            {
                int sz = sizes[i];
                ToolStripMenuItem it = new ToolStripMenuItem(names[i], null, delegate { SetHeight(sz); });
                it.Checked = Math.Abs(S.catHeight - sz) < 6;
                miSize.DropDownItems.Add(it);
            }
            menu.Items.Add(miSize);

            ToolStripMenuItem miSpeed = new ToolStripMenuItem("Speed");
            int[] sp = { 55, 100, 150, 210 };
            string[] spn = { "Calm", "Normal", "Playful", "Zippy" };
            for (int i = 0; i < sp.Length; i++)
            {
                int v = sp[i];
                ToolStripMenuItem it = new ToolStripMenuItem(spn[i], null, delegate { S.speedPct = v; SaveSettings(); BuildMenu(); });
                it.Checked = Math.Abs(S.speedPct - v) < 10;
                miSpeed.DropDownItems.Add(it);
            }
            menu.Items.Add(miSpeed);

            ToolStripMenuItem miPlay = new ToolStripMenuItem("Playful paw swipes");
            miPlay.Checked = S.playful;
            miPlay.Click += delegate { S.playful = !S.playful; SaveSettings(); BuildMenu(); };
            menu.Items.Add(miPlay);

            menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem miAuto = new ToolStripMenuItem("Start with Windows");
            miAuto.Checked = IsAutoStart();
            miAuto.Click += delegate { SetAutoStart(!IsAutoStart()); BuildMenu(); };
            menu.Items.Add(miAuto);

            menu.Items.Add(new ToolStripSeparator());
            ToolStripMenuItem miExit = new ToolStripMenuItem("Exit");
            miExit.Click += delegate { Close(); };
            menu.Items.Add(miExit);
        }
        void ShowMenu(Point p)
        {
            BuildMenu();
            menu.Show(p);
        }

        void ShowSettings()
        {
            SettingsForm f = new SettingsForm();
            f.CatHeight = S.catHeight;
            f.SpeedPct = S.speedPct;
            f.NapAfterSec = S.napAfterSec;
            f.Playful = S.playful;
            f.Antics = S.antics;
            f.DesktopOnly = S.desktopOnly;
            f.DanceToMusic = S.danceToMusic;
            f.AutoStart = IsAutoStart();
            f.PausedCat = S.paused;
            if (f.ShowDialog(this) == DialogResult.OK)
            {
                bool sizeChanged = f.CatHeight != S.catHeight;
                S.catHeight = f.CatHeight;
                S.speedPct = f.SpeedPct;
                S.napAfterSec = f.NapAfterSec;
                S.playful = f.Playful;
                S.antics = f.Antics;
                S.desktopOnly = f.DesktopOnly;
                S.danceToMusic = f.DanceToMusic;
                IruAudio.Enabled = S.danceToMusic;
                S.paused = f.PausedCat;
                ApplyTopMode();
                if (f.AutoStart != IsAutoStart()) SetAutoStart(f.AutoStart);
                SaveSettings();
                if (sizeChanged)
                {
                    BuildSprites();
                    Size = new Size(W, H);
                    Location = new Point((int)Math.Round(cx - W / 2.0), (int)Math.Round(cy - H / 2.0));
                    if (tray != null) tray.Icon = MakeTrayIcon();
                }
                BuildMenu();
                lastTick = sw.Elapsed.TotalSeconds;
                Render();
            }
            else
            {
                f.Dispose();
            }
        }

        void SetHeight(int h)
        {
            S.catHeight = h;
            SaveSettings();
            BuildSprites();
            Size = new Size(W, H);
            // keep cat where it is
            Location = new Point((int)Math.Round(cx - W / 2.0), (int)Math.Round(cy - H / 2.0));
            if (tray != null) tray.Icon = MakeTrayIcon();
            Render();
        }

        static bool IsAutoStart()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))
                {
                    return k != null && k.GetValue("Iru") != null;
                }
            }
            catch { return false; }
        }
        void SetAutoStart(bool on)
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true))
                {
                    if (k == null) return;
                    if (on) k.SetValue("Iru", "\"" + Application.ExecutablePath + "\"");
                    else k.DeleteValue("Iru", false);
                }
            }
            catch { }
        }

        // ---------- lifecycle ----------
        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Point cur = Cursor.Position;
            cx = cur.X - 340; cy = cur.Y;
            Rectangle vs = SystemInformation.VirtualScreen;
            vs0 = vs;
            debugOn = File.Exists(Path.Combine(exeDir, "debug.flag"));
            cx = (float)Math.Max(vs.Left + W / 2.0, Math.Min(vs.Right - W / 2.0, cx));
            cy = (float)Math.Max(vs.Top + H / 2.0, Math.Min(vs.Bottom - H / 2.0, cy));
            Location = new Point((int)Math.Round(cx - W / 2.0), (int)Math.Round(cy - H / 2.0));

            tray = new NotifyIcon();
            tray.Icon = MakeTrayIcon();
            tray.Text = "Iru is ready!!!";
            tray.Visible = true;
            tray.MouseClick += delegate(object s, MouseEventArgs me)
            {
                if (me.Button == MouseButtons.Left) { S.paused = !S.paused; SaveSettings(); BuildMenu(); }
                else if (me.Button == MouseButtons.Right) { BuildMenu(); menu.Show(Cursor.Position); }
            };
            traySetUp = true;
            // startup notification: a short one-shot timer so the icon is in the notification area first
            System.Windows.Forms.Timer hello = new System.Windows.Forms.Timer();
            hello.Interval = 800;
            hello.Tick += delegate
            {
                hello.Stop(); hello.Dispose();
                try { if (tray != null) tray.ShowBalloonTip(6000, "Iru is ready!!!", "Iru is ready!!!", ToolTipIcon.Info); } catch { }
            };
            hello.Start();
            nextGroomAt = 1.6 + rnd.NextDouble() * 1.8;
            IruAudio.Enabled = S.danceToMusic;
            IruAudio.Start();
            ApplyTopMode();
            sw.Start();
            lastTick = 0; lastRender = -1;
            tick = new System.Windows.Forms.Timer();
            tick.Interval = 15;
            tick.Tick += OnTick;
            tick.Start();
            Render();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            try { tick.Stop(); } catch { }
            try { if (tray != null) { tray.Visible = false; tray.Dispose(); } } catch { }
            base.OnFormClosing(e);
        }

        // ---------- tick ----------
        void OnTick(object sender, EventArgs e)
        {
            double now = sw.Elapsed.TotalSeconds;
            double dt = now - lastTick;
            lastTick = now;
            if (dt <= 0) return;
            if (dt > 0.1) dt = 0.1;

            if (debugOn && now - lastDebug > 0.5)
            {
                lastDebug = now;
                try {
                    File.WriteAllText(Path.Combine(exeDir, "debug.txt"), string.Format(
                        "t={0:F1} cur={1},{2} vs={3},{4},{5},{6} c={7:F0},{8:F0} loc={9},{10} sit={11} dir={12} W={13} H={14} dh={15} scrW={16}",
                        now, Cursor.Position.X, Cursor.Position.Y, vs0.Left, vs0.Top, vs0.Right, vs0.Bottom, cx, cy, Left, Top, sitting, dir, W, H, dh,
                        Screen.PrimaryScreen.Bounds.Width) + string.Format(" | lvl={0:F2} flux={1:F2} beat={2:F2} bpm={3} music={4} dance={5} dT={6:F1}", IruAudio.Level, IruMusic.Flux, IruMusic.BeatScore, IruMusic.Bpm, IruMusic.Music, dancing, danceT));
                } catch { }
            }
            if (S.paused) return;

            Rectangle vs = SystemInformation.VirtualScreen;
            Point cur = Cursor.Position;

            // is the pointer standing still?
            if (lastCurInit && cur.X == lastCur.X && cur.Y == lastCur.Y) cursorStillT += dt;
            else cursorStillT = 0;
            lastCur = cur; lastCurInit = true;

            // aim: direction from the cat's centre to the cursor
            double ax = cur.X - cx, ay = cur.Y - cy;
            double alen = Math.Sqrt(ax * ax + ay * ay);
            double ux = alen > 0.001 ? ax / alen : dir;
            double uy = alen > 0.001 ? ay / alen : 0;
            uxs = (float)ux; uys = (float)uy;
            aimDeg = Math.Atan2(ay, ax) * 180.0 / Math.PI;
            if (Math.Abs(cur.X - cx) > 6f) dir = cur.X > cx ? 1 : -1;

            bool lmbDown = (GetAsyncKeyState(0x01) & 0x8000) != 0;   // left mouse button held = scratching the screen
            bool scratchOn = lmbDown && S.antics;

            double speed = 520.0 * (S.speedPct / 100.0);   // default ~520 px/s

            // rest / chase target: slightly below and to the LEFT of the cursor so the text
            // to the right of the cursor stays visible (no more covering what you select)
            double R = dw * 0.27;
            double tx = cur.X - R;
            double ty = cur.Y + dh * 0.22;
            bool flippedToRight = false;
            if (tx < vs.Left + W / 2.0 + 2) { tx = cur.X + R; flippedToRight = true; }
            if (zooming) { tx = zoomX; ty = zoomY; }
            double ctx = Math.Max(vs.Left + W / 2.0, Math.Min(vs.Right - W / 2.0, tx));
            double cty = Math.Max(vs.Top + H / 2.0, Math.Min(vs.Bottom - H / 2.0, ty));
            double dist = Math.Sqrt((ctx - cx) * (ctx - cx) + (cty - cy) * (cty - cy));

            bool changed = false;
            bool musicNow = IruMusic.Music && IruAudio.Level > 0.01f;
            if (!musicNow) dancing = false;

            if (scratchOn && sitting)
            {
                // the user is dragging / scratching the screen with the cursor: stand up and join in
                sitting = false; sitT = 0; runPhase = 0; swipeT = -1;
                grooming = false; bellyUp = false; stalking = false; sniffing = false; napping = false; stretching = -1;
                angDeg = aimDeg; useTop = false; zooming = false;
            }

            if (sitting)
            {
                sitT += dt;
                swipeCool -= dt;
                stalkCool -= dt;

                if (napping)
                {
                    napAnim += dt;
                    if (cursorStillT < 0.25 || alen < Math.Max(30.0, sitR.Width * 0.80) || musicNow)
                    {
                        // wake up: stretch, then sit again (she sits right next to the cursor, so only
                        // a pointer actually on her body - or the pointer moving - wakes her)
                        napping = false;
                        napCool = now + 30.0;
                        if (S.antics) stretching = 0;
                        nextGroomAt = sitT + 1.6 + rnd.NextDouble() * 1.6;
                        changed = true;
                    }
                    else if (now - lastRender >= 0.050) changed = true;
                }
                else if (stretching >= 0)
                {
                    stretching += dt;
                    if (stretching > 0.99) stretching = -1;
                    changed = true;
                }
                else if (swipeT >= 0)
                {
                    swipeT += dt;
                    if (swipeT > 0.24) { swipeT = -1; swipeCool = 1.0 + rnd.NextDouble() * 1.4; }
                    changed = true;
                }
                else if (musicNow && !grooming && !bellyUp && !sniffing && !stalking && stretching < 0)
                {
                    // music is playing: moonwalk glide, one-toe spin, frozen tiptoe, anti-gravity lean (8.4 s),
                    // then the direction flips and she moonwalks back the other way - forever while music plays
                    dancing = true;
                    danceT += dt;
                    double dtm0 = danceT % 8.4;
                    int loopNo = (int)(danceT / 8.4);
                    dir = (loopNo % 2 == 0) ? 1 : -1;   // every loop she turns around
                    if (dtm0 < 3.2)
                    {
                        // moonwalk: she glides BACKWARD, i.e. opposite to the way she faces
                        double gx = cx + (dir < 0 ? 1.0 : -1.0) * 34.0 * dt;
                        double half = dw * 0.60;
                        if (gx > vs.Left + half && gx < vs.Right - half) cx = (float)gx;
                    }
                    changed = true;
                }
                else if (dist > GO_D || (!flippedToRight && cx > cur.X - 10f))
                {
                    // the pointer moved away - or she is resting on the right of it: drop whatever
                    // rest pose she is in and go to the proper spot (left of and below the cursor)
                    sitting = false; sitT = 0; runPhase = 0; swipeT = -1;
                    grooming = false; bellyUp = false; stalking = false; sniffing = false;
                    angDeg = aimDeg;
                    useTop = Math.Abs(uy) > Math.Abs(ux) * 1.1;
                }
                else if (stalking)
                {
                    stalkT += dt; stalkClock += dt;
                    if (stalkT > 0.65)
                    {
                        // pounce!
                        stalking = false; sitting = false; runPhase = 0; grooming = false; swipeT = -1;
                        angDeg = aimDeg; useTop = Math.Abs(uy) > Math.Abs(ux) * 1.1;
                        vx = (float)(ux * speed * 1.6); vy = (float)(uy * speed * 1.6);
                        stalkCool = 14.0 + rnd.NextDouble() * 24.0;
                        changed = true;
                    }
                    else changed = true;
                }
                else if (sniffing)
                {
                    sniffT += dt;
                    if (sniffT > 2.0) { sniffing = false; nextGroomAt = sitT + 1.6 + rnd.NextDouble() * 1.8; }
                    changed = true;
                }
                else if (bellyUp)
                {
                    bellyT += dt;
                    // hovering while she is on her back = belly rubs -> purr hearts
                    if (alen < dw * 0.30 && now > purrUntil) { purrUntil = now + 0.9; changed = true; }
                    if (bellyT > 2.45) { bellyUp = false; nextGroomAt = sitT + 1.2 + rnd.NextDouble() * 1.6; }
                    changed = true;
                }
                else if (grooming)
                {
                    groomT += dt; groomAnim += dt;
                    if (groomT > 2.6 + groomLen)
                    {
                        grooming = false;
                        nextGroomAt = sitT + 1.4 + rnd.NextDouble() * 2.0;
                    }
                    changed = true;
                }
                else
                {
                    // ---- resting: idle behaviours ----
                    if (S.antics && cursorStillT > S.napAfterSec && sitT > 3 && now > napCool)
                    {
                        napping = true; napAnim = 0; changed = true;
                    }
                    else if (S.antics && cursorStillT > 1.0 && alen > 40 && alen < 320 && stalkCool <= 0 && rnd.NextDouble() < 0.3)
                    {
                        // stalk the still cursor: crouch, wiggle, then pounce (next tick block)
                        stalking = true; stalkT = 0; stalkClock = 0; changed = true;
                    }
                    else if (sitT > nextGroomAt)
                    {
                        double r = rnd.NextDouble();
                        if (r < 0.30 && S.playful && alen < 240)
                        {
                            swipeT = 0.0;
                            nextGroomAt = sitT + 1.2 + rnd.NextDouble() * 1.6;
                        }
                        else if (S.antics && r < 0.42)
                        {
                            bellyUp = true; bellyT = 0;
                        }
                        else if (S.antics && r < 0.56)
                        {
                            // zoomies: 2-3 fast dashes across the screen
                            zooming = true; zoomPasses = 2 + rnd.Next(2);
                            zoomDirX = rnd.Next(2) == 0 ? 1 : -1;
                            zoomY = cy;
                            double amp = 420 + rnd.NextDouble() * 500;
                            double zx1 = cx + zoomDirX * amp;
                            if (zx1 < vs.Left + W / 2.0 || zx1 > vs.Right - W / 2.0) { zoomDirX = -zoomDirX; zx1 = cx + zoomDirX * amp; }
                            zoomX = Math.Max(vs.Left + W / 2.0, Math.Min(vs.Right - W / 2.0, zx1));
                            zoomSpeedMul = 2.0;
                            sitting = false; sitT = 0; runPhase = 0;
                            useTop = false; angDeg = zoomDirX > 0 ? 0 : 180; dir = zoomDirX;
                        }
                        else
                        {
                            grooming = true; groomT = 0; groomAnim = 0;
                            groomLen = rnd.NextDouble() * 2.2;
                        }
                        changed = true;
                    }

                    // ---- hover purr: pointer resting on her ----
                    if (alen < Math.Max(30.0, sitR.Width * 0.80)) hoverT += dt; else hoverT = 0;
                    if (hoverT > 0.22 && now > purrUntil)
                    {
                        purrUntil = now + 0.9;   // one heart cycle per ~0.9 s while the pointer stays on her
                        changed = true;
                    }
                }

                if (sitting && now - lastRender >= (grooming || napping ? 0.050 : 0.080)) changed = true;
            }

            if (!sitting)
            {
                if (!zooming)
                {
                    // vertical (up/down) chases use the top-down sprites; side view otherwise (hysteresis)
                    double rt = Math.Abs(uy) / Math.Max(0.0001, Math.Abs(ux));
                    if (rt > 1.30) useTop = true; else if (rt < 0.95) useTop = false;

                    // smooth the aim angle along the shortest arc
                    double dAng = aimDeg - angDeg;
                    while (dAng > 180) dAng -= 360;
                    while (dAng < -180) dAng += 360;
                    angDeg += dAng * (1.0 - Math.Exp(-dt * 14.0));
                }

                double ex = ctx - cx, ey = cty - cy;
                double gain = zooming ? 5.0 : 4.2;
                double vmax = speed * (zooming ? zoomSpeedMul : 1.0);
                double wantVx = ex * gain, wantVy = ey * gain;
                double vm = Math.Sqrt(wantVx * wantVx + wantVy * wantVy);
                if (vm > vmax) { wantVx *= vmax / vm; wantVy *= vmax / vm; }
                double k = 1.0 - Math.Exp(-dt * 9.0);
                vx += (float)((wantVx - vx) * k);
                vy += (float)((wantVy - vy) * k);
                cx += (float)(vx * dt);
                cy += (float)(vy * dt);

                // keep inside the virtual screen
                float minX = vs.Left + W / 2f, maxX = vs.Right - W / 2f;
                float minY = vs.Top + H / 2f, maxY = vs.Bottom - H / 2f;
                if (cx < minX) { cx = minX; vx = 0; }
                if (cx > maxX) { cx = maxX; vx = 0; }
                if (cy < minY) { cy = minY; vy = 0; }
                if (cy > maxY) { cy = maxY; vy = 0; }

                lastDist = (float)dist;
                scratching = scratchOn && dist < 55.0;
                if (scratching) scratchT += dt; else scratchT = 0;

                if (zooming)
                {
                    dir = zoomDirX;
                    angDeg = zoomDirX > 0 ? 0 : 180;
                    if (dist < STOP_D + 8)
                    {
                        zoomPasses--;
                        if (zoomPasses <= 0)
                        {
                            zooming = false;
                            sitting = true; sitT = 0;
                            nextGroomAt = 1.4 + rnd.NextDouble() * 1.6;
                            vx = 0; vy = 0;
                        }
                        else
                        {
                            zoomDirX = -zoomDirX;
                            double amp = 420 + rnd.NextDouble() * 500;
                            zoomX = Math.Max(vs.Left + W / 2.0, Math.Min(vs.Right - W / 2.0, cx + zoomDirX * amp));
                            zoomY = cy;
                        }
                    }
                }
                else if (dist < STOP_D && !scratchOn)
                {
                    sitting = true; sitT = 0; swipeCool = 0.5 + rnd.NextDouble();
                    grooming = false; nextGroomAt = 1.6 + rnd.NextDouble() * 1.8;
                    sniffing = true; sniffT = 0;   // she sniffs the cursor for a moment after catching it
                    vx = 0; vy = 0;
                    cx = (float)ctx; cy = (float)cty;
                }

                runPhase += dt;
                int nf = runOrder[((int)(runPhase / 0.070)) % 4];
                if (nf != runFrame) { runFrame = nf; changed = true; }
                changed = true;
            }

            if (changed) Render();
        }

        // ---------- render ----------
        static double NormRotFull(double deg)
        {
            while (deg > 180) deg -= 360;
            while (deg < -180) deg += 360;
            return deg;
        }

        static double NormRot(double deg)
        {
            while (deg > 90) deg -= 360;
            while (deg < -90) deg += 360;
            return deg;
        }

        void Render()
        {
            lastRender = sw.Elapsed.TotalSeconds;
            gBuf.ResetTransform();
            gBuf.Clear(Color.FromArgb(0, 0, 0, 0));

            bool faceLeft = dir < 0;
            Image img;
            float ox = 0, oy = 0, bob = 0;
            float sq = 1f;
            double rot = 0;      // degrees, clockwise positive
            bool drawZzz = false, drawHearts = false, drawNotes = false;
            spinPivot = 0f;
            spinSqx = 1f;
            spinActive = false;

            if (!sitting && swipeT < 0)
            {
                double ph = runPhase / 0.070;
                if (scratching)
                {
                    // standing up facing the screen, raking her paws (4 frames, 0.09 s each)
                    int sc = ((int)(scratchT / 0.09)) % 4;
                    img = scratchR[sc];
                    bob = (float)(-Math.Abs(Math.Sin(scratchT * Math.PI * 7.0)) * dh * 0.025);
                }
                else if (useTop)
                {
                    img = top[runFrame];
                    sq = (float)(1.0 + 0.028 * Math.Sin(ph * 2.0 * Math.PI));
                    rot = NormRotFull(angDeg + 90.0);   // top sprites are drawn facing up
                }
                else
                {
                    img = faceLeft ? runL[runFrame] : runR[runFrame];
                    bob = (float)(-Math.Abs(Math.Sin(ph * Math.PI)) * dh * 0.05);
                    rot = NormRot(angDeg - (faceLeft ? 180 : 0));
                }
            }
            else if (swipeT >= 0 && sitting)
            {
                // paw swat: upright swipe sprite, small reach toward the cursor (no jump)
                img = faceLeft ? swipeL : swipeR;
                double t = Math.Min(1.0, swipeT / 0.24);
                double lunge = Math.Sin(t * Math.PI);
                ox = (float)(uxs * dw * 0.12 * lunge);
                oy = (float)(uys * dw * 0.10 * lunge);
                sq = (float)(1.0 + 0.030 * lunge);
            }
            else if (stalking && sitting)
            {
                // crouched, wiggling her back end before the pounce
                int ci = ((int)(stalkClock / 0.085)) % 4;
                img = faceLeft ? crouchL[ci] : crouchR[ci];
                rot = (faceLeft ? -1 : 1) * 1.2 * Math.Sin(stalkClock * 2.0 * Math.PI * 6.0);
                bob = (float)(dh * 0.02);
            }
            else if (stretching >= 0 && sitting)
            {
                int si = Math.Min(3, (int)(stretching / 0.24));
                img = faceLeft ? stretchL[si] : stretchR[si];
                sq = 1f;
            }
            else if (sniffing && sitting)
            {
                // sniffing the cursor: extend the head once and keep sniffing there for ~2 s
                int si;
                if (sniffT < 0.26) si = 0;                              // lean forward
                else if (sniffT < 0.52) si = 1;                         // stretch the neck out
                else si = (((int)((sniffT - 0.52) / 0.10)) % 2 == 0) ? 2 : 1;   // nose out / slight draw-in = sniffing pulses
                img = faceLeft ? sniffL[si] : sniffR[si];
                if (si == 2) { ox = dir * 2f; bob = (float)(dh * 0.008); }      // tiny push toward the cursor
            }
            else if (bellyUp && sitting)
            {
                // rolling onto her back, belly up, asking for scratches (4 frames)
                int bi = ((int)(bellyT / 0.35)) % 4;
                img = faceLeft ? bellyL[bi] : bellyR[bi];
            }
            else if (grooming && sitting)
            {
                // 4-frame lick cycle, 0.10 s per frame: head-up -> tongue out -> contact -> lick
                int gi = groomOrder[(int)((groomAnim / 0.10) % 4)];
                img = faceLeft ? groomL[gi] : groomR[gi];
                bool low = (gi == 0 || gi == 3);
                bob = low ? (float)(dh * 0.012) : (float)(-dh * 0.018);
            }
            else if (dancing && sitting)
            {
                // routine on an 8.4 s loop: moonwalk (0-3.2 s, 8 slow strides) -> one-toe spin (3.2-4.4 s)
                // -> frozen tiptoe (4.4-6.4 s) -> anti-gravity lean (6.4-8.4 s)
                double dtm = danceT % 8.4;
                int dk;
                bool spinFlip = false;
                if (dtm < 3.2) dk = (int)(dtm / 0.40) % 2;                      // moonwalk stride A / B, slow
                else if (dtm < 4.4)
                {
                    // Tasmanian-devil spin IN PLACE on one toe: she turns round the vertical axis fast (2.5 rev/s).
                    // A flat sprite cannot really turn its back, so the body squeezes edge-on (width = |cos|)
                    // and pops out mirrored - the classic cartoon turntable spin: upright, on the same toe, like a top
                    double th = (dtm - 3.2) * 2.0 * Math.PI * 2.5;
                    double cs = Math.Cos(th);
                    spinSqx = (float)Math.Max(0.10, Math.Abs(cs));
                    spinFlip = cs < 0;
                    spinActive = true;
                    spinTheta = th;
                    dk = 3;
                }
                else if (dtm < 6.4) dk = 4;                                     // frozen tiptoe pose
                else dk = 5;                                                    // anti-gravity lean
                img = (faceLeft != spinFlip) ? danceL[dk] : danceR[dk];
                if (dtm >= 3.2 && dtm < 4.4) { rot = 0; bob = 0; }            // spin: stays on the toe, no lift, no tilt
                else if (dk == 4) bob = (float)(-Math.Abs(Math.Sin((dtm - 4.4) * 4.0)) * dh * 0.008);   // tiny toe bounce
                else if (dk == 5) bob = (float)(Math.Sin((dtm - 6.4) * 3.2) * dh * 0.004);              // lean, trembling
                else bob = (float)(-Math.Abs(Math.Sin(dtm * Math.PI * 2.5)) * dh * 0.012);               // moonwalk bob
                drawNotes = true;
            }
            else if (napping && sitting)
            {
                img = faceLeft ? sleepL : sleepR;
                sq = (float)(1.0 + 0.012 * Math.Sin(napAnim * 2.2));
                drawZzz = true;
            }
            else
            {
                img = faceLeft ? sitL : sitR;
                sq = (float)(1.0 + 0.010 * Math.Sin(sitT * 2.2));
            }

            double nowS = sw.Elapsed.TotalSeconds;
            if (purrUntil > nowS && sitting && !napping) drawHearts = true;

            // soft shadow on the "floor" under the cat
            float groundY = H / 2f + dh * 0.55f;
            float shadowW = dw * 0.60f * sq;
            float shadowH = Math.Max(8f, dh * 0.085f);
            float shX = W / 2f - shadowW / 2f + ox * 0.5f;
            for (int i = 0; i < 4; i++)
            {
                float grow = i * 5f;
                int a = 36 - i * 8;
                using (SolidBrush sb = new SolidBrush(Color.FromArgb(a, 0, 0, 0)))
                    gBuf.FillEllipse(sb, shX - grow, groundY - shadowH / 2f - grow * 0.5f, shadowW + grow * 2f, shadowH + grow);
            }

            // sprite drawn centred on the cat's centre, rotated so the face points at the cursor
            float drawW = img.Width * sq, drawH = img.Height * sq;
            gBuf.TranslateTransform(W / 2f + ox, H / 2f + oy + bob + spinPivot);
            gBuf.RotateTransform((float)rot);
            if (spinActive)
            {
                // motion smear: a fan of fading silhouettes from slightly earlier angles of the turn
                for (int k = 6; k >= 1; k--)
                {
                    double tk = spinTheta - k * 0.13;
                    float sk = (float)Math.Max(0.10, Math.Abs(Math.Cos(tk)));
                    float gw = drawW * sk;
                    float al = 0.62f - k * 0.085f;                 // 0.535 down to 0.11
                    using (ImageAttributes ia = new ImageAttributes())
                    {
                        ColorMatrix cm = new ColorMatrix();
                        cm.Matrix33 = al;
                        ia.SetColorMatrix(cm, ColorMatrixFlag.Default, ColorAdjustType.Bitmap);
                        gBuf.DrawImage(img, new Rectangle((int)Math.Round(-gw / 2f), (int)Math.Round(-drawH / 2f - spinPivot), (int)Math.Round(gw), (int)Math.Round(drawH)),
                                       0, 0, img.Width, img.Height, GraphicsUnit.Pixel, ia);
                    }
                }
            }
            gBuf.DrawImage(img, -drawW * spinSqx / 2f, -drawH / 2f - spinPivot, drawW * spinSqx, drawH);
            gBuf.ResetTransform();

            if (drawZzz) DrawZzz();
            if (drawHearts) DrawHearts(nowS);
            if (drawNotes) DrawNotes();

            Point loc = new Point((int)Math.Round(cx - W / 2.0), (int)Math.Round(cy - H / 2.0));
            if (Location != loc) Location = loc;
            Push();
        }

        void DrawZzz()
        {
            float baseX = W / 2f + dw * 0.16f;
            float baseY = H / 2f - dh * 0.30f;
            for (int i = 0; i < 3; i++)
            {
                double phase = (napAnim * 0.55 + i * 0.42) % 1.35;
                double t = phase / 1.35;
                int alpha = (int)(235 * Math.Sin(Math.PI * t));
                if (alpha < 8) continue;
                float size = (float)(dh * (0.13 + 0.05 * i) * (0.7 + 0.5 * t));
                using (Font f = new Font("Segoe UI", size, FontStyle.Bold | FontStyle.Italic, GraphicsUnit.Pixel))
                using (SolidBrush shb = new SolidBrush(Color.FromArgb(alpha / 3, 0, 0, 0)))
                using (SolidBrush br = new SolidBrush(Color.FromArgb(alpha, 255, 255, 255)))
                {
                    float zx = baseX + (float)(t * dw * 0.22) + i * 3;
                    float zy = baseY - (float)(t * dh * 0.55) - i * 4;
                    gBuf.DrawString("Z", f, shb, zx + 1.5f, zy + 1.5f);
                    gBuf.DrawString("Z", f, br, zx, zy);
                }
            }
        }


        void DrawNotes()
        {
            float baseX = W / 2f + dw * 0.22f;
            float baseY = H / 2f - dh * 0.34f;
            for (int i = 0; i < 2; i++)
            {
                double phase = (danceT * 0.45 + i * 0.5) % 1.0;
                double t = phase;
                int alpha = (int)(240 * Math.Sin(Math.PI * t));
                if (alpha < 10) continue;
                float size = (float)(dh * (0.26 + 0.06 * i));
                float nx = baseX + (float)(t * dw * 0.34) + i * 7f;
                float ny = baseY - (float)(t * dh * 0.62) - i * 5f;
                using (Font fn = new Font("Segoe UI Symbol", size, FontStyle.Bold, GraphicsUnit.Pixel))
                using (SolidBrush sh = new SolidBrush(Color.FromArgb(alpha / 3, 0, 0, 0)))
                using (SolidBrush br = new SolidBrush(Color.FromArgb(alpha, 150, 220, 255)))
                {
                    gBuf.DrawString("\u266A", fn, sh, nx + 1.5f, ny + 1.5f);
                    gBuf.DrawString("\u266A", fn, br, nx, ny);
                }
            }
        }

        void DrawHearts(double nowS)
        {
            double life = 0.9;
            double t = 1.0 - Math.Max(0.0, (purrUntil - nowS) / life);
            if (t < 0) t = 0;
            if (t > 1) t = 1;
            for (int i = 0; i < 2; i++)
            {
                double tt = Math.Min(1.0, t + i * 0.18);
                int alpha = (int)(245 * Math.Sin(Math.PI * tt));
                if (alpha < 6) continue;
                float hs = dh * (0.26f + 0.08f * i);
                float hx = W / 2f + (float)(dw * 0.08 + tt * dw * 0.18) + i * 5f;
                float hy = H / 2f - (float)(dh * 0.38 + tt * dh * 0.32) - i * 4f;
                using (GraphicsPath hp = HeartPath(hx, hy, hs))
                using (SolidBrush b = new SolidBrush(Color.FromArgb((int)(alpha * (1.0 - i * 0.25)), 255, 90, 120)))
                    gBuf.FillPath(b, hp);
            }
        }

        static GraphicsPath HeartPath(float cxh, float cyh, float s)
        {
            GraphicsPath hp = new GraphicsPath(FillMode.Winding);
            float r = s * 0.24f;
            hp.AddEllipse(cxh - 2 * r, cyh - r * 1.5f, 2 * r, 2 * r);
            hp.AddEllipse(cxh, cyh - r * 1.5f, 2 * r, 2 * r);
            hp.AddPolygon(new PointF[] {
                new PointF(cxh - 2 * r + 0.03f * s, cyh - r * 0.25f),
                new PointF(cxh + 2 * r, cyh - r * 0.25f),
                new PointF(cxh, cyh + s * 0.52f) });
            return hp;
        }

        void Push()
        {
            IntPtr hdc = GetDC(IntPtr.Zero);
            IntPtr mem = CreateCompatibleDC(hdc);
            IntPtr hbmp = frame.GetHbitmap(Color.FromArgb(0));
            IntPtr old = SelectObject(mem, hbmp);
            POINT dst; dst.x = Left; dst.y = Top;
            SIZE sz; sz.cx = W; sz.cy = H;
            POINT src; src.x = 0; src.y = 0;
            BLENDFUNCTION bf; bf.BlendOp = 0; bf.BlendFlags = 0; bf.SourceConstantAlpha = 255; bf.AlphaFormat = 1;
            UpdateLayeredWindow(Handle, hdc, ref dst, ref sz, mem, ref src, 0, ref bf, 2);
            SelectObject(mem, old);
            DeleteObject(hbmp);
            DeleteDC(mem);
            ReleaseDC(IntPtr.Zero, hdc);
        }
    }


    class SettingsForm : Form
    {
        // snapshot fields: the caller sets these AFTER construction; read into controls in OnShown
        public int CatHeight = 80;
        public int SpeedPct = 100;
        public int NapAfterSec = 40;
        public bool Playful = true;
        public bool Antics = true;
        public bool DesktopOnly = false;
        public bool DanceToMusic = true;
        public bool AutoStart = false;
        public bool PausedCat = false;

        TrackBar tbSize, tbSpeed, tbNap;
        Label lblSizeVal, lblSpeedVal, lblSpeedHint, lblNapVal;
        CheckBox cbPlayful, cbAntics, cbDance, cbDesktop, cbAuto, cbPause;
        bool loading = true;

        public SettingsForm()
        {
            Text = "Iru settings";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(440, 498);
            BackColor = Color.FromArgb(28, 30, 36);
            ForeColor = Color.FromArgb(234, 236, 240);
            Font = new Font("Segoe UI", 10f);
            TopMost = true;

            Label title = new Label();
            title.Text = "Iru settings";
            title.Font = new Font("Segoe UI", 13f, FontStyle.Bold);
            title.ForeColor = Color.FromArgb(255, 255, 255);
            title.AutoSize = true;
            title.Location = new Point(16, 12);
            Controls.Add(title);

            Label lSize = new Label();
            lSize.Text = "Cat size (height in pixels)";
            lSize.AutoSize = true;
            lSize.Location = new Point(16, 56);
            Controls.Add(lSize);

            lblSizeVal = new Label();
            lblSizeVal.AutoSize = true;
            lblSizeVal.Font = new Font("Segoe UI", 10f, FontStyle.Bold);
            lblSizeVal.ForeColor = Color.FromArgb(120, 190, 255);
            lblSizeVal.Location = new Point(360, 56);
            lblSizeVal.TextAlign = ContentAlignment.MiddleRight;
            lblSizeVal.Size = new Size(64, 20);
            lblSizeVal.AutoSize = false;
            Controls.Add(lblSizeVal);

            tbSize = new TrackBar();
            tbSize.Minimum = 60;
            tbSize.Maximum = 260;
            tbSize.TickFrequency = 20;
            tbSize.SmallChange = 2;
            tbSize.LargeChange = 10;
            tbSize.AutoSize = false;
            tbSize.Size = new Size(404, 34);
            tbSize.Location = new Point(14, 80);
            tbSize.BackColor = Color.FromArgb(28, 30, 36);
            tbSize.Scroll += delegate { lblSizeVal.Text = tbSize.Value + " px"; };
            Controls.Add(tbSize);

            Label lSpeed = new Label();
            lSpeed.Text = "Speed";
            lSpeed.AutoSize = true;
            lSpeed.Location = new Point(16, 126);
            Controls.Add(lSpeed);

            lblSpeedVal = new Label();
            lblSpeedVal.AutoSize = false;
            lblSpeedVal.Size = new Size(120, 20);
            lblSpeedVal.Font = new Font("Segoe UI", 10f, FontStyle.Bold);
            lblSpeedVal.ForeColor = Color.FromArgb(120, 190, 255);
            lblSpeedVal.Location = new Point(304, 126);
            lblSpeedVal.TextAlign = ContentAlignment.MiddleRight;
            Controls.Add(lblSpeedVal);

            tbSpeed = new TrackBar();
            tbSpeed.Minimum = 40;
            tbSpeed.Maximum = 250;
            tbSpeed.TickFrequency = 30;
            tbSpeed.SmallChange = 5;
            tbSpeed.LargeChange = 15;
            tbSpeed.AutoSize = false;
            tbSpeed.Size = new Size(404, 34);
            tbSpeed.Location = new Point(14, 150);
            tbSpeed.BackColor = Color.FromArgb(28, 30, 36);
            tbSpeed.Scroll += delegate { UpdateSpeedLabels(); };
            Controls.Add(tbSpeed);

            lblSpeedHint = new Label();
            lblSpeedHint.AutoSize = true;
            lblSpeedHint.ForeColor = Color.FromArgb(150, 156, 168);
            lblSpeedHint.Font = new Font("Segoe UI", 9f);
            lblSpeedHint.Location = new Point(16, 186);
            Controls.Add(lblSpeedHint);

            Label lNap = new Label();
            lNap.Text = "Nap - sleep after the cursor rests for";
            lNap.AutoSize = true;
            lNap.Location = new Point(16, 214);
            Controls.Add(lNap);

            lblNapVal = new Label();
            lblNapVal.AutoSize = false;
            lblNapVal.Size = new Size(90, 20);
            lblNapVal.Font = new Font("Segoe UI", 10f, FontStyle.Bold);
            lblNapVal.ForeColor = Color.FromArgb(120, 190, 255);
            lblNapVal.Location = new Point(334, 214);
            lblNapVal.TextAlign = ContentAlignment.MiddleRight;
            Controls.Add(lblNapVal);

            tbNap = new TrackBar();
            tbNap.Minimum = 10;
            tbNap.Maximum = 300;
            tbNap.TickFrequency = 30;
            tbNap.SmallChange = 5;
            tbNap.LargeChange = 30;
            tbNap.AutoSize = false;
            tbNap.Size = new Size(404, 34);
            tbNap.Location = new Point(14, 238);
            tbNap.BackColor = Color.FromArgb(28, 30, 36);
            tbNap.Scroll += delegate { lblNapVal.Text = tbNap.Value + " s"; };
            Controls.Add(tbNap);

            cbPlayful = new CheckBox();
            cbPlayful.Text = "Playful: random paw swipes while resting";
            cbPlayful.AutoSize = true;
            cbPlayful.Location = new Point(16, 282);
            Controls.Add(cbPlayful);

            cbAntics = new CheckBox();
            cbAntics.Text = "Extra antics: stalk, zoomies, belly-up, nap, purr";
            cbAntics.AutoSize = true;
            cbAntics.Location = new Point(16, 308);
            Controls.Add(cbAntics);

            cbDance = new CheckBox();
            cbDance.Text = "Dance to music (beat detection; sits still for movies)";
            cbDance.AutoSize = true;
            cbDance.Location = new Point(16, 334);
            Controls.Add(cbDance);

            cbDesktop = new CheckBox();
            cbDesktop.Text = "Only on the desktop (behind all windows)";
            cbDesktop.AutoSize = true;
            cbDesktop.Location = new Point(16, 360);
            Controls.Add(cbDesktop);

            cbAuto = new CheckBox();
            cbAuto.Text = "Start with Windows";
            cbAuto.AutoSize = true;
            cbAuto.Location = new Point(16, 386);
            Controls.Add(cbAuto);

            cbPause = new CheckBox();
            cbPause.Text = "Pause the cat";
            cbPause.AutoSize = true;
            cbPause.Location = new Point(16, 412);
            Controls.Add(cbPause);

            Button ok = new Button();
            ok.Text = "OK";
            ok.Size = new Size(86, 30);
            ok.Location = new Point(250, 456);
            ok.BackColor = Color.FromArgb(60, 120, 200);
            ok.ForeColor = Color.White;
            ok.FlatStyle = FlatStyle.Flat;
            ok.FlatAppearance.BorderSize = 0;
            ok.DialogResult = DialogResult.OK;
            ok.Click += delegate
            {
                CatHeight = tbSize.Value;
                SpeedPct = tbSpeed.Value;
                NapAfterSec = tbNap.Value;
                Playful = cbPlayful.Checked;
                Antics = cbAntics.Checked;
                DanceToMusic = cbDance.Checked;
                DesktopOnly = cbDesktop.Checked;
                AutoStart = cbAuto.Checked;
                PausedCat = cbPause.Checked;
                DialogResult = DialogResult.OK;
                Close();
            };
            Controls.Add(ok);

            Button cancel = new Button();
            cancel.Text = "Cancel";
            cancel.Size = new Size(86, 30);
            cancel.Location = new Point(342, 456);
            cancel.BackColor = Color.FromArgb(52, 56, 66);
            cancel.ForeColor = Color.FromArgb(234, 236, 240);
            cancel.FlatStyle = FlatStyle.Flat;
            cancel.FlatAppearance.BorderSize = 0;
            cancel.DialogResult = DialogResult.Cancel;
            Controls.Add(cancel);

            AcceptButton = ok;
            CancelButton = cancel;
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            tbSize.Value = Math.Max(tbSize.Minimum, Math.Min(tbSize.Maximum, CatHeight));
            tbSpeed.Value = Math.Max(tbSpeed.Minimum, Math.Min(tbSpeed.Maximum, SpeedPct));
            lblSizeVal.Text = tbSize.Value + " px";
            tbNap.Value = Math.Max(tbNap.Minimum, Math.Min(tbNap.Maximum, NapAfterSec));
            lblNapVal.Text = tbNap.Value + " s";
            UpdateSpeedLabels();
            cbPlayful.Checked = Playful;
            cbAntics.Checked = Antics;
            cbDance.Checked = DanceToMusic;
            cbDesktop.Checked = DesktopOnly;
            cbAuto.Checked = AutoStart;
            cbPause.Checked = PausedCat;
            loading = false;
        }

        void UpdateSpeedLabels()
        {
            lblSpeedVal.Text = tbSpeed.Value + " %";
            int pxPerSec = (int)Math.Round(520.0 * tbSpeed.Value / 100.0);
            lblSpeedHint.Text = "about " + pxPerSec + " px per second  (Normal = 100 %, 40-250 %)";
        }
    }
}
