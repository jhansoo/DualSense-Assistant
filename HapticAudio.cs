using System.Buffers.Binary;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace DS5Dongle.Settings;

internal sealed class HapticAudio : IDisposable
{
    private static readonly PropertyKey ContainerKey = new(new Guid("8C7ED206-3F8A-4827-B3AB-AE9E1FAEFC6C"), 2);
    private readonly MMDevice endpoint;
    private readonly WasapiOut output;
    public HapticAudioBuffer? Buffer { get; }
    public volatile bool Failed;

    private HapticAudio(MMDevice endpoint, IWaveProvider source)
    {
        this.endpoint = endpoint;
        Buffer = source as HapticAudioBuffer;
        output = new WasapiOut(endpoint, AudioClientShareMode.Shared, true, 12);
        try
        {
            output.PlaybackStopped += (_, args) => Failed = args.Exception is not null;
            output.Init(source);
            output.Play();
        }
        catch
        {
            output.Dispose();
            throw;
        }
    }

    public static HapticAudio? TryOpen(MMDeviceEnumerator devices, string captureId, AudioSamples input, ControllerSession controller) =>
        OpenMatchingDevice(devices, captureId, controller,
            mix => new HapticAudioBuffer(input, mix, () => controller.AudioHapticsReady));

    public static async Task PlayDemoAsync(ControllerSession controller, CancellationToken stop)
    {
        const string unavailable = "找不到此手柄的四声道输出。请通过 USB 连接，并在 Windows 声音设置中启用手柄扬声器。";
        try
        {
            using var devices = new MMDeviceEnumerator();
            HapticDemo? demo = null;
            using var output = OpenMatchingDevice(devices, null, controller, mix => demo = new HapticDemo(mix))
                ?? throw new IOException(L10n.Text(unavailable));
            long deadline = Environment.TickCount64 + 4200;
            while (!demo!.Finished)
            {
                if (output.Failed || Environment.TickCount64 > deadline)
                    throw new IOException(L10n.Text("系统音频输出已中断。"));
                await Task.Delay(20, stop).ConfigureAwait(false);
            }
            await Task.Delay(45, stop).ConfigureAwait(false);
        }
        catch (Exception error) when (error is COMException or ArgumentException or InvalidOperationException or NotSupportedException)
        {
            throw new IOException(L10n.Text(unavailable), error);
        }
    }

    private static HapticAudio? OpenMatchingDevice(MMDeviceEnumerator devices, string? captureId,
        ControllerSession controller, Func<WaveFormat, IWaveProvider> createSource)
    {
        Guid container = ControllerAudioContainer(controller);
        if (container == Guid.Empty)
            return null;

        foreach (MMDevice candidate in devices.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
        {
            bool owned = false;
            try
            {
                // Match the physical controller via PnP. Avoid feeding output back into its own capture.
                if (candidate.ID == captureId || EndpointContainer(candidate) != container)
                    continue;
                using var client = candidate.AudioClient;
                WaveFormat mix = client.MixFormat;
                if (mix.Channels != 4)
                    continue;
                var result = new HapticAudio(candidate, createSource(mix));
                owned = true;
                return result;
            }
            catch (Exception error) when (error is COMException or InvalidDataException or ArgumentException or InvalidOperationException) { }
            finally
            {
                if (!owned)
                    candidate.Dispose();
            }
        }
        return null;
    }

    internal static Guid ControllerAudioContainer(ControllerSession controller)
    {
        if (controller.Kind == ConnectionKind.Bluetooth)
            return Guid.Empty;
        Guid container = WindowsHid.GetControllerContainer(controller.Device.Path);
        return container == new Guid("00000000-0000-0000-FFFF-FFFFFFFFFFFF") ? Guid.Empty : container;
    }

    internal static Guid EndpointContainer(MMDevice device)
    {
        try
        {
            if (device.Properties.Contains(ContainerKey))
            {
                object value = device.Properties[ContainerKey].Value;
                if (value is Guid container)
                    return container;
                if (value is string text && Guid.TryParse(text, out container))
                    return container;
            }
        }
        catch (Exception error) when (error is COMException or NotSupportedException or ArgumentException or InvalidOperationException) { }
        return WindowsHid.GetAudioContainer(device.ID);
    }

    public void Dispose()
    {
        try { output.Dispose(); }
        finally { endpoint.Dispose(); }
    }
}

internal sealed class HapticAudioBuffer : IWaveProvider
{
    private readonly AudioSamples source;
    private readonly AudioSamples destination;
    private readonly Func<bool> enabled;
    private readonly float[] ring;
    private readonly object gate = new();
    private readonly float dcRate, upperRate;
    private float dcLeft, dcRight, lastLeft, lastRight;
    private int readIndex, count, phase;
    public WaveFormat WaveFormat { get; }

    public HapticAudioBuffer(AudioSamples source, WaveFormat output, Func<bool> enabled)
    {
        this.source = source;
        this.enabled = enabled;
        WaveFormat = output;
        destination = new AudioSamples(output);
        if (destination.Channels != 4 || destination.SampleBytes < 2)
            throw new InvalidDataException(L10n.Text("当前音频输出格式无法用于震动。"));
        ring = new float[Math.Max(1, output.SampleRate * 24 / 1000) * 2];
        dcRate = (float)(1 - Math.Exp(-2 * Math.PI * 24 / source.SampleRate));
        upperRate = (float)(1 - Math.Exp(-2 * Math.PI * 365 / source.SampleRate));
    }

    public void Add(ReadOnlySpan<byte> data, int strength)
    {
        lock (gate)
        {
            float gain = strength / 100f * 2f;
            for (int i = 0; i <= data.Length - source.FrameBytes; i += source.FrameBytes)
            {
                float left = source.Read(data, i);
                float right = source.Channels == 1 ? left : source.Read(data, i + source.SampleBytes);
                float previousLeft = lastLeft, previousRight = lastRight;
                lastLeft += upperRate * (left - (dcLeft += dcRate * (left - dcLeft)) - lastLeft);
                lastRight += upperRate * (right - (dcRight += dcRate * (right - dcRight)) - lastRight);
                phase += destination.SampleRate;
                while (phase >= source.SampleRate)
                {
                    phase -= source.SampleRate;
                    float t = 1f - (float)phase / destination.SampleRate;
                    Push(Shape((previousLeft + (lastLeft - previousLeft) * t) * gain),
                        Shape((previousRight + (lastRight - previousRight) * t) * gain));
                }
            }
        }
    }

    private static float Shape(float sample) => sample / (1 + Math.Abs(sample));

    private void Push(float left, float right)
    {
        if (count == ring.Length)
        {
            readIndex = (readIndex + 2) % ring.Length;
            count -= 2;
        }
        int write = (readIndex + count) % ring.Length;
        ring[write] = left;
        ring[write + 1] = right;
        count += 2;
    }

    public int Read(byte[] buffer, int offset, int byteCount)
    {
        var output = buffer.AsSpan(offset, byteCount);
        output.Clear();
        lock (gate)
        {
            if (!enabled())
            {
                readIndex = count = 0;
                return byteCount;
            }
            for (int i = 0; i <= byteCount - destination.FrameBytes && count != 0; i += destination.FrameBytes)
            {
                // Front channels carry speaker/headphone audio. Send the waveform to channels 3 and 4 only.
                destination.Write(output, i + destination.SampleBytes * 2, ring[readIndex]);
                destination.Write(output, i + destination.SampleBytes * 3, ring[readIndex + 1]);
                readIndex = (readIndex + 2) % ring.Length;
                count -= 2;
            }
        }
        return byteCount;
    }
}

internal sealed class AudioSamples
{
    private readonly WaveFormat format;
    private readonly bool ieeeFloat;
    public int SampleBytes { get; }
    public int FrameBytes => format.BlockAlign;
    public int SampleRate => format.SampleRate;
    public int Channels => format.Channels;

    public AudioSamples(WaveFormat input)
    {
        format = input is WaveFormatExtensible extended ? extended.ToStandardWaveFormat() : input;
        ieeeFloat = format.Encoding == WaveFormatEncoding.IeeeFloat;
        SampleBytes = format.BitsPerSample / 8;
        if (SampleRate <= 0 || Channels <= 0 || input.BlockAlign != Channels * SampleBytes ||
            (ieeeFloat ? SampleBytes != 4 : format.Encoding != WaveFormatEncoding.Pcm || SampleBytes is < 1 or > 4))
            throw new InvalidDataException(L10n.Text("当前音频输出格式无法用于震动。"));
    }

    public float Read(ReadOnlySpan<byte> data, int offset)
    {
        var sample = data.Slice(offset, SampleBytes);
        if (ieeeFloat)
        {
            float value = BinaryPrimitives.ReadSingleLittleEndian(sample);
            return float.IsFinite(value) ? Math.Clamp(value, -1, 1) : 0;
        }
        return SampleBytes switch
        {
            1 => (sample[0] - 128) / 128f,
            2 => BinaryPrimitives.ReadInt16LittleEndian(sample) / 32768f,
            3 => ((sample[0] | (sample[1] << 8) | (sample[2] << 16)) << 8 >> 8) / 8388608f,
            _ => BinaryPrimitives.ReadInt32LittleEndian(sample) / 2147483648f
        };
    }

    public void Write(Span<byte> data, int offset, float value)
    {
        var sample = data.Slice(offset, SampleBytes);
        if (ieeeFloat)
            BinaryPrimitives.WriteSingleLittleEndian(sample, value);
        else if (SampleBytes == 2)
            BinaryPrimitives.WriteInt16LittleEndian(sample, (short)(value * short.MaxValue));
        else if (SampleBytes == 3)
        {
            int encoded = (int)(value * 8388607);
            sample[0] = (byte)encoded;
            sample[1] = (byte)(encoded >> 8);
            sample[2] = (byte)(encoded >> 16);
        }
        else if (SampleBytes == 4)
            BinaryPrimitives.WriteInt32LittleEndian(sample, (int)(value * int.MaxValue));
    }
}
