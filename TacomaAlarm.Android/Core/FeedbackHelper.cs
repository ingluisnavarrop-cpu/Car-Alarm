using Android.Content;
using Android.Media;
using Android.OS;

namespace TacomaAlarm.AndroidApp.Core;

public enum FeedbackPattern
{
    Lock,
    Unlock,
    Mute,
    Panic,
    HoldTick,
    KeyFlipOpen,
    KeyFlipClose,
}

/// <summary>
/// Retroalimentación háptica moderna y tonos automotrices sintetizados en memoria sin recursos pesados.
/// </summary>
public static class FeedbackHelper
{
    private const int SampleRate = 44100;

    public static void Play(Context context, FeedbackPattern pattern)
    {
        var prefs = new AlarmPreferences(context);
        if (prefs.HapticsEnabled)
        {
            TriggerHaptic(context, pattern);
        }
        if (prefs.SoundsEnabled && pattern != FeedbackPattern.HoldTick)
        {
            PlaySynthesizedTone(pattern);
        }
    }

    public static void TriggerHaptic(Context context, FeedbackPattern pattern)
    {
        try
        {
            Vibrator? vibrator = null;
            if (OperatingSystem.IsAndroidVersionAtLeast(31))
            {
                var vm = context.GetSystemService(Context.VibratorManagerService) as VibratorManager;
                vibrator = vm?.DefaultVibrator;
            }
            else
            {
#pragma warning disable CA1422
                vibrator = context.GetSystemService(Context.VibratorService) as Vibrator;
#pragma warning restore CA1422
            }

            if (vibrator is null || !vibrator.HasVibrator)
            {
                return;
            }

            VibrationEffect effect = pattern switch
            {
                FeedbackPattern.Lock => VibrationEffect.CreateOneShot(45, 220)!,
                FeedbackPattern.Unlock => VibrationEffect.CreateWaveform(new long[] { 0, 35, 65, 35 }, new[] { 0, 190, 0, 230 }, -1)!,
                FeedbackPattern.Mute => VibrationEffect.CreateOneShot(25, 130)!,
                FeedbackPattern.Panic => VibrationEffect.CreateWaveform(new long[] { 0, 60, 50, 90 }, new[] { 0, 255, 0, 255 }, -1)!,
                FeedbackPattern.KeyFlipOpen => VibrationEffect.CreateWaveform(new long[] { 0, 16, 36, 26 }, new[] { 0, 175, 0, 240 }, -1)!,
                FeedbackPattern.KeyFlipClose => VibrationEffect.CreateOneShot(24, 210)!,
                _ => VibrationEffect.CreateOneShot(18, 120)!,
            };

            vibrator.Vibrate(effect);
        }
        catch
        {
            // Ignora dispositivos sin motor háptico.
        }
    }

    private static void PlaySynthesizedTone(FeedbackPattern pattern)
    {
        Task.Run(() =>
        {
            try
            {
                short[] samples = pattern switch
                {
                    FeedbackPattern.Lock => BuildChirp(980.0, 1180.0, 85),
                    FeedbackPattern.Unlock => ConcatWithGap(BuildTone(880.0, 60), BuildTone(1320.0, 75), 45),
                    FeedbackPattern.Mute => BuildTone(620.0, 55),
                    FeedbackPattern.Panic => ConcatWithGap(BuildTone(1480.0, 65), BuildTone(1760.0, 95), 40),
                    FeedbackPattern.KeyFlipOpen => BuildMetallicKeyOpen(),
                    FeedbackPattern.KeyFlipClose => BuildMetallicKeyClose(),
                    _ => Array.Empty<short>(),
                };

                if (samples.Length == 0)
                {
                    return;
                }

                int byteLen = samples.Length * sizeof(short);
                AudioAttributes attrs = new AudioAttributes.Builder()!
                    .SetUsage(AudioUsageKind.AssistanceSonification)!
                    .SetContentType(AudioContentType.Sonification)!
                    .Build()!;

                AudioFormat format = new AudioFormat.Builder()!
                    .SetEncoding(Encoding.Pcm16bit)!
                    .SetSampleRate(SampleRate)!
                    .SetChannelMask(ChannelOut.Mono)!
                    .Build()!;

                using var track = new AudioTrack.Builder()!
                    .SetAudioAttributes(attrs)!
                    .SetAudioFormat(format)!
                    .SetBufferSizeInBytes(byteLen)!
                    .SetTransferMode(AudioTrackMode.Static)!
                    .Build()!;

                track.Write(samples, 0, samples.Length);
                track.Play();

                int durationMs = (samples.Length * 1000 / SampleRate) + 40;
                Thread.Sleep(durationMs);
                track.Stop();
            }
            catch
            {
                // Ignora fallos de salida de audio en modo silencio / ocupado.
            }
        });
    }

    private static short[] BuildTone(double freqHz, int durationMs) => BuildChirp(freqHz, freqHz, durationMs);

    private static short[] BuildChirp(double startHz, double endHz, int durationMs)
    {
        int count = SampleRate * durationMs / 1000;
        short[] pcm = new short[count];
        int fade = Math.Max(1, count / 6);
        double phase = 0.0;

        for (int i = 0; i < count; i++)
        {
            double t = (double)i / count;
            double freq = startHz + (endHz - startHz) * t;
            phase += 2.0 * Math.PI * freq / SampleRate;

            double env = 1.0;
            if (i < fade)
            {
                env = (double)i / fade;
            }
            else if (i > count - fade)
            {
                env = (double)(count - i) / fade;
            }

            double wave = Math.Sin(phase) * 0.72 + Math.Sin(phase * 2.0) * 0.14;
            pcm[i] = (short)(wave * env * 12000.0);
        }

        return pcm;
    }

    private static short[] ConcatWithGap(short[] first, short[] second, int gapMs)
    {
        int gapSamples = SampleRate * gapMs / 1000;
        short[] combined = new short[first.Length + gapSamples + second.Length];
        Array.Copy(first, 0, combined, 0, first.Length);
        Array.Copy(second, 0, combined, first.Length + gapSamples, second.Length);
        return combined;
    }

    private static short[] BuildMetallicKeyOpen()
    {
        short[] releaseClick = BuildMetallicImpulse(10, 420.0, 0.72, 13500.0, 0x13579BDFu, new[] { 3400.0, 5280.0, 7650.0 });
        short[] springSlide = BuildMetallicSlide(28, 3200.0, 0x2468ACE1u);
        short[] lockClack = BuildMetallicImpulse(22, 210.0, 0.65, 19500.0, 0x9E3779B9u, new[] { 1420.0, 2890.0, 4610.0, 6840.0 });
        return ConcatWithGap(ConcatWithGap(releaseClick, springSlide, 14), lockClack, 10);
    }

    private static short[] BuildMetallicKeyClose()
    {
        short[] springSlide = BuildMetallicSlide(18, 2600.0, 0x7F4A7C15u);
        short[] latchClick = BuildMetallicImpulse(16, 290.0, 0.70, 17000.0, 0x517CC1B7u, new[] { 1880.0, 3620.0, 5740.0 });
        return ConcatWithGap(springSlide, latchClick, 8);
    }

    private static short[] BuildMetallicImpulse(
        int durationMs,
        double decayRate,
        double noiseMix,
        double gain,
        uint seed,
        double[] metallicPartialsHz)
    {
        int count = SampleRate * durationMs / 1000;
        short[] pcm = new short[count];
        uint state = seed;
        double prevNoise = 0.0;
        double toneMix = 1.0 - noiseMix;
        double partialNorm = 1.0 / Math.Max(1, metallicPartialsHz.Length);

        for (int i = 0; i < count; i++)
        {
            double tSec = (double)i / SampleRate;
            double attack = i < 12 ? (double)i / 12.0 : 1.0;
            double env = attack * Math.Exp(-tSec * decayRate);

            state = state * 1664525u + 1013904223u;
            double white = ((state >> 8) / 8388608.0) - 1.0;
            double hpNoise = white - prevNoise * 0.72;
            prevNoise = white;

            double metal = 0.0;
            for (int p = 0; p < metallicPartialsHz.Length; p++)
            {
                metal += Math.Sin(2.0 * Math.PI * metallicPartialsHz[p] * tSec);
            }
            metal *= partialNorm;

            double val = (hpNoise * noiseMix + metal * toneMix) * env * gain;
            pcm[i] = (short)Math.Clamp(Math.Round(val), short.MinValue, short.MaxValue);
        }

        return pcm;
    }

    private static short[] BuildMetallicSlide(int durationMs, double gain, uint seed)
    {
        int count = SampleRate * durationMs / 1000;
        short[] pcm = new short[count];
        uint state = seed;
        double prevNoise = 0.0;

        for (int i = 0; i < count; i++)
        {
            double t = (double)i / count;
            double env = Math.Sin(Math.PI * t);

            state = state * 1664525u + 1013904223u;
            double white = ((state >> 8) / 8388608.0) - 1.0;
            double hpNoise = white - prevNoise * 0.72;
            prevNoise = white;

            double val = hpNoise * env * gain;
            pcm[i] = (short)Math.Clamp(Math.Round(val), short.MinValue, short.MaxValue);
        }

        return pcm;
    }
}
