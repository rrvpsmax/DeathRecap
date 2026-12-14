using System;
using System.Collections.Concurrent;
using System.IO;
using System.Media;
using System.Reflection;
using System.Threading;

namespace DeathRecap;

public enum AudioAlertKind
{
    Bomb,
    Volatile,
    DetonateDead,
    ManaSiphoner,
    Degen,
    Safety,
    CraftSafe
}

/// <summary>
/// Dependency-free audio alert engine for Windows (.NET 10 / ExileApi).
/// Supports custom .wav files in config/DeathRecap/sounds/ via System.Media.SoundPlayer
/// and built-in Windows SAPI TTS via COM ProgID ("SAPI.SpVoice") on a dedicated background worker thread.
/// </summary>
public sealed class AudioAlertManager : IDisposable
{
    private readonly ConcurrentQueue<(string WavFile, string TtsText, string Mode, int Volume, int Rate, bool PreferRu)> _queue = new();
    private readonly AutoResetEvent _signal = new(false);
    private readonly Thread _worker;
    private volatile bool _disposed;
    private string _soundsDir = "";
    private readonly ConcurrentDictionary<AudioAlertKind, double> _lastPlayedSec = new();

    public string SoundsDirectory => _soundsDir;

    public AudioAlertManager()
    {
        _worker = new Thread(WorkerLoop)
        {
            IsBackground = true,
            Name = "DeathRecapAudioWorker"
        };
        _worker.SetApartmentState(ApartmentState.MTA);
        _worker.Start();
    }

    public void Initialize(string configDir, string pluginDir = null)
    {
        _soundsDir = Path.Combine(configDir, "sounds");
        try
        {
            Directory.CreateDirectory(_soundsDir);

            // Auto-copy bundled default .wav files from plugin folder (Compiled or Source) into config/DeathRecap/sounds/
            // Never overwrites user's custom .wav files.
            if (!string.IsNullOrWhiteSpace(pluginDir))
            {
                string[] candidateDirs =
                {
                    Path.Combine(pluginDir, "sounds"),
                    Path.GetFullPath(Path.Combine(pluginDir, "..", "..", "Source", "DeathRecap", "sounds"))
                };
                foreach (var srcDir in candidateDirs)
                {
                    if (!Directory.Exists(srcDir)) continue;
                    foreach (var srcFile in Directory.GetFiles(srcDir, "*.wav"))
                    {
                        var dstFile = Path.Combine(_soundsDir, Path.GetFileName(srcFile));
                        if (!File.Exists(dstFile))
                            File.Copy(srcFile, dstFile, overwrite: false);
                    }
                    break;
                }
            }

            var readmePath = Path.Combine(_soundsDir, "README_SOUNDS.txt");
            if (!File.Exists(readmePath))
            {
                File.WriteAllText(readmePath,
                    "Put optional custom .wav files here for DeathRecap audio alerts:\n" +
                    "  volatile.wav  - Volatile Core / Meteor\n" +
                    "  dd.wav        - Detonate Dead / Corpse Explosion\n" +
                    "  siphoner.wav  - Mana Siphoner / Lightning Mirage\n" +
                    "  bomb.wav      - Other ground bombs / hazards (fallback)\n" +
                    "  degen.wav     - Live DoT / ground degen warning\n" +
                    "  safety.wav    - Live safety alert (low res / AG / Sentinel)\n" +
                    "  safe.wav      - Map Crafter STOP-SAFE chime\n");
            }
        }
        catch { /* safe ignore */ }
    }

    public void Trigger(AudioAlertKind kind, string mode, int volume, int ttsRate, double nowSec, double cooldownSec, string customTtsText = null)
    {
        if (_disposed || string.IsNullOrWhiteSpace(mode) || mode.Equals("Off", StringComparison.OrdinalIgnoreCase))
            return;

        if (_lastPlayedSec.TryGetValue(kind, out var last) && nowSec - last < cooldownSec)
            return;

        _lastPlayedSec[kind] = nowSec;

        // Avoid queue buildup during chaotic fights
        if (_queue.Count >= 3)
            return;

        var wavName = kind switch
        {
            AudioAlertKind.Volatile => "volatile.wav",
            AudioAlertKind.DetonateDead => "dd.wav",
            AudioAlertKind.ManaSiphoner => "siphoner.wav",
            AudioAlertKind.Degen => "degen.wav",
            AudioAlertKind.Safety => "safety.wav",
            AudioAlertKind.CraftSafe => "safe.wav",
            _ => "bomb.wav"
        };

        var tts = !string.IsNullOrWhiteSpace(customTtsText) ? customTtsText : GetDefaultPhrase(kind);
        _queue.Enqueue((wavName, tts, mode, Math.Clamp(volume, 10, 100), Math.Clamp(ttsRate, -3, 6), Loc.IsRu));
        _signal.Set();
    }

    public void PlayTest(string mode, int volume, int ttsRate)
    {
        var effectiveMode = string.Equals(mode, "Off", StringComparison.OrdinalIgnoreCase) ? "Windows TTS" : mode;
        var phrase = Loc.T("Death Recap audio test. Bomb alert!", "Проверка звука. Опасная бомба!");
        _queue.Enqueue(("bomb.wav", phrase, effectiveMode, Math.Clamp(volume, 10, 100), Math.Clamp(ttsRate, -3, 6), Loc.IsRu));
        _signal.Set();
    }

    private static string GetDefaultPhrase(AudioAlertKind kind) => kind switch
    {
        AudioAlertKind.Volatile => Loc.T("Bomb!", "Бомба!"),
        AudioAlertKind.DetonateDead => Loc.T("Corpse explosion!", "Взрыв трупов!"),
        AudioAlertKind.ManaSiphoner => Loc.T("Lightning ring!", "Кольцо молнии!"),
        AudioAlertKind.Degen => Loc.T("Ground pool! Move!", "Лужа! Отойди!"),
        AudioAlertKind.Safety => Loc.T("Check defenses!", "Проверь защиты!"),
        AudioAlertKind.CraftSafe => Loc.T("Stop! Map ready!", "Стоп! Карта готова!"),
        _ => Loc.T("Dodge!", "Отойди!")
    };

    private void WorkerLoop()
    {
        object sapiVoice = null;
        bool sapiTried = false;

        while (!_disposed)
        {
            _signal.WaitOne(500);
            while (_queue.TryDequeue(out var job) && !_disposed)
            {
                try
                {
                    bool wantsWav = job.Mode.Contains("WAV", StringComparison.OrdinalIgnoreCase);
                    bool wantsTts = job.Mode.Contains("TTS", StringComparison.OrdinalIgnoreCase);
                    bool wantsBeep = job.Mode.Equals("Beep", StringComparison.OrdinalIgnoreCase);

                    bool playedWav = false;
                    if (wantsWav)
                        playedWav = TryPlayWav(job.WavFile);

                    if (wantsTts && (!playedWav || job.Mode.Contains("+", StringComparison.Ordinal)))
                    {
                        if (!sapiTried)
                        {
                            sapiTried = true;
                            sapiVoice = TryCreateSapiVoice();
                        }
                        if (!TrySpeakSapi(sapiVoice, job.TtsText, job.Volume, job.Rate, job.PreferRu))
                        {
                            // Fallback beep if SAPI unavailable on stripped Windows
                            PlaySystemBeep(job.WavFile == "safe.wav");
                        }
                    }
                    else if (wantsBeep || (wantsWav && !playedWav))
                    {
                        PlaySystemBeep(job.WavFile == "safe.wav");
                    }
                }
                catch { /* never crash background thread */ }
            }
        }
    }

    private bool TryPlayWav(string fileName)
    {
        if (string.IsNullOrWhiteSpace(_soundsDir)) return false;
        try
        {
            var path = Path.Combine(_soundsDir, fileName);
            if (!File.Exists(path) && fileName != "bomb.wav" && fileName != "safe.wav")
                path = Path.Combine(_soundsDir, "bomb.wav");
            if (!File.Exists(path)) return false;

            using var sp = new SoundPlayer(path);
            sp.Play();
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void PlaySystemBeep(bool isPositive)
    {
        try
        {
            if (isPositive) SystemSounds.Asterisk.Play();
            else SystemSounds.Exclamation.Play();
        }
        catch { /* ignore */ }
    }

    private static object TryCreateSapiVoice()
    {
        try
        {
            var t = Type.GetTypeFromProgID("SAPI.SpVoice");
            return t != null ? Activator.CreateInstance(t) : null;
        }
        catch
        {
            return null;
        }
    }

    private static bool TrySpeakSapi(object voice, string text, int volume, int rate, bool preferRu)
    {
        if (voice == null || string.IsNullOrWhiteSpace(text)) return false;
        try
        {
            var t = voice.GetType();
            TrySelectVoiceLanguage(voice, t, preferRu);
            t.InvokeMember("Volume", BindingFlags.SetProperty, null, voice, new object[] { volume });
            t.InvokeMember("Rate", BindingFlags.SetProperty, null, voice, new object[] { rate });
            // SVSFlagsAsync (1) | SVSFPurgeBeforeSpeak (2) = 3 so alerts never pile up or block
            t.InvokeMember("Speak", BindingFlags.InvokeMethod, null, voice, new object[] { text, 3 });
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void TrySelectVoiceLanguage(object voice, Type voiceType, bool preferRu)
    {
        try
        {
            // Language=419 (Russian) or 409 (English US)
            var langFilter = preferRu ? "Language=419" : "Language=409";
            var voices = voiceType.InvokeMember("GetVoices", BindingFlags.InvokeMethod, null, voice, new object[] { langFilter, "" });
            if (voices == null) return;
            var vt = voices.GetType();
            int count = Convert.ToInt32(vt.InvokeMember("Count", BindingFlags.GetProperty, null, voices, null));
            if (count > 0)
            {
                var first = vt.InvokeMember("Item", BindingFlags.InvokeMethod, null, voices, new object[] { 0 });
                if (first != null)
                    voiceType.InvokeMember("Voice", BindingFlags.SetProperty, null, voice, new object[] { first });
            }
        }
        catch { /* keep default system voice */ }
    }

    public void Dispose()
    {
        _disposed = true;
        try { _signal.Set(); } catch { /* ignore */ }
    }
}
