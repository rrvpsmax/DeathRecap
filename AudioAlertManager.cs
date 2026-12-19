using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Media;
using System.Reflection;
using System.Security.Cryptography;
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
/// Supports custom .wav files in config/DeathRecap/sounds/ with real PCM volume scaling via System.Media.SoundPlayer
/// and built-in Windows SAPI TTS via COM ProgID ("SAPI.SpVoice") on a dedicated background worker thread.
/// </summary>
public sealed class AudioAlertManager : IDisposable
{
    // SHA-256 hashes of legacy sharp bundled sounds so Initialize() can safely upgrade them
    // to the softer pack without ever overwriting user's own custom .wav files.
    private static readonly HashSet<string> LegacyDefaultWavHashes = new(StringComparer.OrdinalIgnoreCase)
    {
        "d45a4711e9c3c8e2a5c92646365e8e9e310fbf9278bc66eb7ef1f14cc638f29f", // old bomb.wav
        "12e0dd893f2e88577ea07e72db02f4bd66d1e84bb6b87284dfa9d678c7aca2ed", // old dd.wav
        "9a6c8f65533512f7b8a72efae26f90dd3d66ece63e0b20ae24dc7e86fde917cb", // old degen.wav
        "03631881d3f3379065b60269d5ba4f761c31d72fc589ef174a4bfe128fa57a97", // old safety.wav
        "cf3a0c3f1f401bc11d829b2afb1343372d1877680c7241e932c89de90b15e96e", // old safe.wav
        "231faa5130755fc9afe1becf145356495eb038057f53866e6c1c995a5949f63a", // old siphoner.wav
        "10ae535256c89e542af3f3b7c06f2330f2e74cc76c1b3431ea4f7cd4f5b353f2", // old volatile.wav
    };

    private readonly ConcurrentQueue<(string WavFile, string TtsText, string Mode, int Volume, int Rate, bool PreferRu)> _queue = new();
    private readonly AutoResetEvent _signal = new(false);
    private readonly Thread _worker;
    private volatile bool _disposed;
    private string _soundsDir = "";
    private readonly ConcurrentDictionary<AudioAlertKind, double> _lastPlayedSec = new();
    private readonly object _playerLock = new();
    private SoundPlayer _activePlayer;
    private MemoryStream _activeStream;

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
            // Upgrades legacy bundled files automatically, but never overwrites user's custom .wav files.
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
                        if (!File.Exists(dstFile) || IsLegacyDefaultWav(dstFile))
                            File.Copy(srcFile, dstFile, overwrite: true);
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

    private static bool IsLegacyDefaultWav(string filePath)
    {
        try
        {
            using var fs = File.OpenRead(filePath);
            var hash = SHA256.HashData(fs);
            return LegacyDefaultWavHashes.Contains(Convert.ToHexString(hash));
        }
        catch
        {
            return false;
        }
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
        _queue.Enqueue((wavName, tts, mode, Math.Clamp(volume, 0, 100), Math.Clamp(ttsRate, -3, 6), Loc.IsRu));
        _signal.Set();
    }

    public void PlayTest(string mode, int volume, int ttsRate)
    {
        var effectiveMode = string.Equals(mode, "Off", StringComparison.OrdinalIgnoreCase) ? "Windows TTS" : mode;
        var phrase = Loc.T("Death Recap audio test. Bomb alert!", "Проверка звука. Опасная бомба!");
        _queue.Enqueue(("bomb.wav", phrase, effectiveMode, Math.Clamp(volume, 0, 100), Math.Clamp(ttsRate, -3, 6), Loc.IsRu));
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
                    if (job.Volume <= 0)
                        continue;

                    bool wantsWav = job.Mode.Contains("WAV", StringComparison.OrdinalIgnoreCase);
                    bool wantsTts = job.Mode.Contains("TTS", StringComparison.OrdinalIgnoreCase);
                    bool wantsBeep = job.Mode.Equals("Beep", StringComparison.OrdinalIgnoreCase);

                    bool playedWav = false;
                    if (wantsWav)
                        playedWav = TryPlayWav(job.WavFile, job.Volume);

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

    private bool TryPlayWav(string fileName, int volume)
    {
        if (string.IsNullOrWhiteSpace(_soundsDir)) return false;
        if (volume <= 0) return true;
        try
        {
            var path = Path.Combine(_soundsDir, fileName);
            if (!File.Exists(path) && fileName != "bomb.wav" && fileName != "safe.wav")
                path = Path.Combine(_soundsDir, "bomb.wav");
            if (!File.Exists(path)) return false;

            var wavBytes = File.ReadAllBytes(path);
            if (volume < 100)
                ScaleWavVolumeInPlace(wavBytes, volume);

            lock (_playerLock)
            {
                if (_disposed) return false;
                DisposeActivePlayerLocked();

                var ms = new MemoryStream(wavBytes, writable: false);
                var sp = new SoundPlayer(ms);
                sp.Load();
                sp.Play();
                _activeStream = ms;
                _activePlayer = sp;
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Scales PCM / IEEE-float sample amplitude inside a RIFF/WAVE buffer in-place using a smooth perceptual curve.
    /// Supports 8/16/24/32-bit PCM and 32-bit IEEE float, including files with extra metadata chunks before "data".
    /// </summary>
    private static void ScaleWavVolumeInPlace(byte[] wav, int volume)
    {
        if (wav == null || wav.Length < 44) return;
        if (wav[0] != 'R' || wav[1] != 'I' || wav[2] != 'F' || wav[3] != 'F') return;
        if (wav[8] != 'W' || wav[9] != 'A' || wav[10] != 'V' || wav[11] != 'E') return;

        int audioFormat = 0;
        int bitsPerSample = 0;
        int dataOffset = -1;
        int dataSize = 0;

        int pos = 12;
        while (pos + 8 <= wav.Length)
        {
            uint chunkId = BinaryPrimitives.ReadUInt32LittleEndian(wav.AsSpan(pos, 4));
            int chunkSize = BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(pos + 4, 4));
            if (chunkSize < 0) break;

            int payloadOffset = pos + 8;
            int available = Math.Min(chunkSize, wav.Length - payloadOffset);
            if (available < 0) break;

            // "fmt " = 0x20746D66
            if (chunkId == 0x20746D66 && available >= 16)
            {
                audioFormat = BinaryPrimitives.ReadUInt16LittleEndian(wav.AsSpan(payloadOffset, 2));
                bitsPerSample = BinaryPrimitives.ReadUInt16LittleEndian(wav.AsSpan(payloadOffset + 14, 2));

                // WAVE_FORMAT_EXTENSIBLE (0xFFFE): read actual subformat tag from first 2 bytes of SubFormat GUID (offset 24)
                if (audioFormat == 0xFFFE && available >= 26)
                    audioFormat = BinaryPrimitives.ReadUInt16LittleEndian(wav.AsSpan(payloadOffset + 24, 2));
            }
            // "data" = 0x61746164
            else if (chunkId == 0x61746164)
            {
                dataOffset = payloadOffset;
                dataSize = available;
                break;
            }

            // RIFF chunks are word-aligned (padded by 1 byte if odd size)
            int step = 8 + chunkSize + (chunkSize & 1);
            if (step <= 8 || pos + step > wav.Length) break;
            pos += step;
        }

        if (dataOffset < 0 || dataSize <= 0) return;

        // Perceptual volume curve: 50% slider feels roughly half as loud (~-11 dB)
        float norm = Math.Clamp(volume, 0, 100) / 100f;
        float gain = MathF.Pow(norm, 1.8f);

        int end = dataOffset + dataSize;
        if (audioFormat == 1 && bitsPerSample == 16)
        {
            for (int i = dataOffset; i + 2 <= end; i += 2)
            {
                short s = BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(i, 2));
                int scaled = (int)MathF.Round(s * gain);
                short clamped = (short)Math.Clamp(scaled, short.MinValue, short.MaxValue);
                BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(i, 2), clamped);
            }
        }
        else if (audioFormat == 1 && bitsPerSample == 8)
        {
            for (int i = dataOffset; i < end; i++)
            {
                int centered = wav[i] - 128;
                int scaled = (int)MathF.Round(centered * gain) + 128;
                wav[i] = (byte)Math.Clamp(scaled, 0, 255);
            }
        }
        else if (audioFormat == 1 && bitsPerSample == 24)
        {
            for (int i = dataOffset; i + 3 <= end; i += 3)
            {
                int s = wav[i] | (wav[i + 1] << 8) | (wav[i + 2] << 16);
                if ((s & 0x800000) != 0) s |= unchecked((int)0xFF000000);
                int scaled = (int)Math.Round(s * (double)gain);
                scaled = Math.Clamp(scaled, -8388608, 8388607);
                wav[i] = (byte)(scaled & 0xFF);
                wav[i + 1] = (byte)((scaled >> 8) & 0xFF);
                wav[i + 2] = (byte)((scaled >> 16) & 0xFF);
            }
        }
        else if (audioFormat == 1 && bitsPerSample == 32)
        {
            for (int i = dataOffset; i + 4 <= end; i += 4)
            {
                int s = BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(i, 4));
                long scaled = (long)Math.Round(s * (double)gain);
                int clamped = (int)Math.Clamp(scaled, int.MinValue, int.MaxValue);
                BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(i, 4), clamped);
            }
        }
        else if (audioFormat == 3 && bitsPerSample == 32)
        {
            for (int i = dataOffset; i + 4 <= end; i += 4)
            {
                float s = BinaryPrimitives.ReadSingleLittleEndian(wav.AsSpan(i, 4));
                float scaled = Math.Clamp(s * gain, -1f, 1f);
                BinaryPrimitives.WriteSingleLittleEndian(wav.AsSpan(i, 4), scaled);
            }
        }
    }

    private void DisposeActivePlayerLocked()
    {
        try { _activePlayer?.Stop(); } catch { /* ignore */ }
        try { _activePlayer?.Dispose(); } catch { /* ignore */ }
        try { _activeStream?.Dispose(); } catch { /* ignore */ }
        _activePlayer = null;
        _activeStream = null;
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
        lock (_playerLock)
        {
            DisposeActivePlayerLocked();
        }
    }
}
