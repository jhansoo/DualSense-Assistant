using NAudio.Wave;

namespace DS5Dongle.Settings;

// Tactile sweep parameters adapted from Gamepadly SDK, MIT (Licenses/Gamepadly-MIT.txt).
// Synthesize at the device mix rate. Channels 1 and 2 stay silent, even when headphones are plugged in.
internal sealed class HapticDemo : IWaveProvider
{
    private readonly AudioSamples format;
    private readonly float[] left, right;
    private int position;
    public WaveFormat WaveFormat { get; }
    public bool Finished => Volatile.Read(ref position) >= left.Length;

    public HapticDemo(WaveFormat mix)
    {
        WaveFormat = mix;
        format = new AudioSamples(mix);
        if (format.Channels != 4 || format.SampleBytes < 2 || format.SampleRate is < 8000 or > 384000)
            throw new InvalidDataException();
        left = new float[format.SampleRate * 3];
        right = new float[left.Length];

        // Four light taps, a travelling ratchet, a pair of recoils, then two low impacts.
        for (int i = 0; i < 4; i++)
            Sweep(160 + i * 155, 32, 290, 210, .32, i % 2);
        for (int i = 0; i < 12; i++)
            Sweep(880 + i * 52, 22, 180, 110, .30, i / 11.0, triangle: true);
        Sweep(1640, 75, 115, 46, .43, 1, triangle: true);
        Sweep(1840, 75, 115, 46, .43, 0, triangle: true);
        Sweep(2120, 120, 95, 220, .34, .5, triangle: true);
        Sweep(2450, 140, 75, 34, .49, .35);
        Sweep(2720, 140, 75, 34, .49, .65);
    }

    private void Sweep(int startMs, int lengthMs, double from, double to, double gain, double pan, bool triangle = false)
    {
        int start = startMs * format.SampleRate / 1000;
        int length = lengthMs * format.SampleRate / 1000;
        for (int i = 0; i < length; i++)
        {
            double u = (double)i / length;
            double wave = Math.Sin(Math.Tau * i / format.SampleRate * (from + (to - from) * u * .5));
            if (triangle) wave = 2 / Math.PI * Math.Asin(wave);
            double sample = wave * gain * Math.Min(1, u * 10) * (1 - u);
            left[start + i] = (float)(sample * Math.Sqrt(1 - pan));
            right[start + i] = (float)(sample * Math.Sqrt(pan));
        }
    }

    public int Read(byte[] buffer, int offset, int count)
    {
        Span<byte> output = buffer.AsSpan(offset, count);
        output.Clear();
        int frame = position;
        for (int i = 0; i <= count - format.FrameBytes && frame < left.Length; i += format.FrameBytes, frame++)
        {
            format.Write(output, i + format.SampleBytes * 2, left[frame]);
            format.Write(output, i + format.SampleBytes * 3, right[frame]);
        }
        Volatile.Write(ref position, frame);
        return count;
    }
}
