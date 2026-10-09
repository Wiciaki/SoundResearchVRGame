using UnityEngine;

/// <summary>
/// Procedurally generated, seamlessly looping noise.
/// An MP3 cannot loop without a click: the encoder adds priming/padding silence
/// at both ends of the file. Generated noise with a short crossfade at the loop
/// point has no audible seam.
///
/// Colors: "white" (flat spectrum, the 2023 stimulus) or "pink" (-3 dB/octave,
/// less hiss, closer to natural broadband sounds). Pink uses Paul Kellet's
/// 7-pole approximation.
/// </summary>
public static class WhiteNoiseClip
{
    public const string White = "white";
    public const string Pink = "pink";

    private static AudioClip cached;
    private static string cachedKey;

    /// <param name="seed">Deterministic seed so every participant hears the same noise.</param>
    /// <param name="amplitude">Peak amplitude in [0,1]. 0.5 leaves headroom for many overlapping sources.</param>
    /// <param name="seconds">Buffer length. Longer buffers only cost memory.</param>
    /// <param name="color">"white" or "pink".</param>
    public static AudioClip Get(int seed = 12345, float amplitude = 0.5f, float seconds = 4f, string color = White)
    {
        bool pink = color == Pink;
        string key = $"{seed}_{amplitude:0.###}_{seconds:0.##}_{(pink ? Pink : White)}";
        if (cached && cachedKey == key) return cached;

        int rate = AudioSettings.outputSampleRate;
        if (rate <= 0) rate = 48000;
        int length = Mathf.Max(rate, Mathf.RoundToInt(rate * seconds));
        int fade = Mathf.Min(length / 8, Mathf.RoundToInt(rate * 0.05f));   // 50 ms loop crossfade
        int warmup = pink ? rate : 0;                                         // let the pink filter settle

        var rng = new System.Random(seed);
        var data = new float[length + fade];
        double b0 = 0, b1 = 0, b2 = 0, b3 = 0, b4 = 0, b5 = 0, b6 = 0;
        double sum = 0;
        float peak = 0f;

        for (int i = -warmup; i < length + fade; i++)
        {
            double w = rng.NextDouble() * 2.0 - 1.0;
            double v;
            if (pink)
            {
                b0 = 0.99886 * b0 + w * 0.0555179;
                b1 = 0.99332 * b1 + w * 0.0750759;
                b2 = 0.96900 * b2 + w * 0.1538520;
                b3 = 0.86650 * b3 + w * 0.3104856;
                b4 = 0.55000 * b4 + w * 0.5329522;
                b5 = -0.7616 * b5 - w * 0.0168980;
                v = (b0 + b1 + b2 + b3 + b4 + b5 + b6 + w * 0.5362) * 0.11;
                b6 = w * 0.115926;
            }
            else v = w;

            if (i < 0) continue;
            float f = (float)v;
            data[i] = f;
            sum += f;
            float a = Mathf.Abs(f);
            if (a > peak) peak = a;
        }

        // Remove the (tiny) DC offset and normalise to the requested peak.
        float mean = (float)(sum / data.Length);
        float gain = peak > 1e-6f ? amplitude / (peak - Mathf.Abs(mean)) : amplitude;
        for (int i = 0; i < data.Length; i++) data[i] = (data[i] - mean) * gain;

        // Crossfade the tail into the head so the loop point is continuous.
        var looped = new float[length];
        System.Array.Copy(data, looped, length);
        for (int i = 0; i < fade; i++)
        {
            float t = (i + 1f) / (fade + 1f);
            looped[i] = looped[i] * t + data[length + i] * (1f - t);
        }

        cached = AudioClip.Create($"Noise_{key}", length, 1, rate, false);
        cached.SetData(looped, 0);
        cachedKey = key;
        return cached;
    }
}
