using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace DS5Dongle.Settings;

internal sealed class AudioVibration
{
    public static async Task RunAsync(ControllerSession controller, Func<int> strength, Action<bool> routeChanged, CancellationToken cancellation)
    {
        using var devices = new MMDeviceEnumerator();
        bool changed;
        do
        {
            if (cancellation.IsCancellationRequested)
                return;
            using var endpoint = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            try
            {
                changed = await RunForEndpointAsync(controller, strength, routeChanged, devices, endpoint, true, cancellation).ConfigureAwait(false);
            }
            catch (LoopbackEventException) when (!cancellation.IsCancellationRequested)
            {
                changed = await RunForEndpointAsync(controller, strength, routeChanged, devices, endpoint, false, cancellation).ConfigureAwait(false);
            }
            catch (LoopbackEventException) { return; }
        } while (changed);
    }

    private static async Task<bool> RunForEndpointAsync(ControllerSession controller, Func<int> strength,
        Action<bool> routeChanged, MMDeviceEnumerator devices, MMDevice endpoint, bool useEvents, CancellationToken cancellation)
    {
        using var dataReady = new SemaphoreSlim(0, 1);
        using var capture = new LowLatencyLoopback(endpoint, useEvents);
        var source = new AudioSamples(capture.WaveFormat);
        var levels = new AudioVibrationLevels(source);
        string endpointId = endpoint.ID;
        HapticAudio? haptics = HapticAudio.TryOpen(devices, endpointId, source, controller);
        HapticAudioBuffer? activeBuffer = haptics?.Buffer;
        var ended = new TaskCompletionSource<Exception?>(TaskCreationOptions.RunContinuationsAsynchronously);
        capture.DataAvailable += (_, data) =>
        {
            var samples = data.Buffer.AsSpan(0, data.BytesRecorded);
            levels.Add(samples);
            Volatile.Read(ref activeBuffer)?.Add(samples, strength());
            if (dataReady.CurrentCount == 0)
                dataReady.Release();
        };
        capture.RecordingStopped += (_, args) => ended.TrySetResult(args.Exception);
        bool recording = false;
        int previous = -1;
        long nextEndpointCheck = Environment.TickCount64 + 1500;
        try
        {
            if (haptics is not null)
            {
                try { controller.PrepareAudioHaptics(); }
                catch (Exception error) when (error is IOException or InvalidDataException or TimeoutException)
                {
                    haptics.Dispose();
                    haptics = null;
                    activeBuffer = null;
                }
            }
            try { capture.StartRecording(); }
            catch (COMException error) when (useEvents) { throw new LoopbackEventException(error); }
            recording = true;
            routeChanged(haptics is not null);
            while (!cancellation.IsCancellationRequested)
            {
                bool stopped = ended.Task.IsCompleted;
                long now = Environment.TickCount64;
                if (stopped || now >= nextEndpointCheck)
                {
                    using var preferred = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                    if (!endpointId.Equals(preferred.ID, StringComparison.Ordinal))
                        return true;
                    nextEndpointCheck = now + 1500;
                }
                if (stopped)
                    throw new IOException(L10n.Text("系统音频输出已中断。"), await ended.Task.ConfigureAwait(false));

                if (haptics?.Failed == true)
                {
                    Volatile.Write(ref activeBuffer, null);
                    haptics.Dispose();
                    controller.ReleaseAudioHaptics();
                    haptics = null;
                    routeChanged(false);
                }
                if (haptics is not null)
                {
                    if (!controller.AudioHapticsReady)
                        controller.PrepareAudioHaptics();
                }
                else
                {
                    int motors = levels.ReadMotors(strength());
                    if (motors != previous)
                    {
                        controller.SetCompatibleVibration((byte)motors, (byte)(motors >> 8), fromAudio: true);
                        previous = motors;
                    }
                }
                await dataReady.WaitAsync(40, cancellation).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        finally
        {
            if (recording && !ended.Task.IsCompleted)
            {
                capture.StopRecording();
                await Task.WhenAny(ended.Task, Task.Delay(700)).ConfigureAwait(false);
            }
            if (haptics is not null)
            {
                controller.ReleaseAudioHaptics();
                haptics.Dispose();
            }
            else
            {
                try { controller.SetCompatibleVibration(0, 0, fromAudio: true); }
                catch (Exception error) when (error is IOException or TimeoutException or InvalidDataException) { }
            }
        }
        return false;
    }

    private sealed class LowLatencyLoopback(MMDevice source, bool useEvents) : WasapiCapture(source, useEvents, 12)
    {
        protected override AudioClientStreamFlags GetAudioClientStreamFlags() => AudioClientStreamFlags.Loopback;
    }

    private sealed class LoopbackEventException(COMException error) : Exception(error.Message, error);
}

internal sealed class AudioVibrationLevels
{
    private readonly AudioSamples format;
    private readonly int blockFrames;
    private readonly float bassCoefficient, midCoefficient;
    private readonly float[] bassState, midState;
    private float bassSquares, midSquares, smoothBass, smoothMid;
    private int frames;
    private int intensity;
    private long lastLevel;

    public AudioVibrationLevels(WaveFormat input) : this(new AudioSamples(input)) { }

    public AudioVibrationLevels(AudioSamples input)
    {
        format = input;
        blockFrames = Math.Max(1, format.SampleRate / 125);
        bassCoefficient = (float)(1 - Math.Exp(-2 * Math.PI * 85 / format.SampleRate));
        midCoefficient = (float)(1 - Math.Exp(-2 * Math.PI * 270 / format.SampleRate));
        bassState = new float[format.Channels];
        midState = new float[format.Channels];
    }

    public void Add(ReadOnlySpan<byte> data)
    {
        int blockAlign = format.FrameBytes;
        for (int frame = 0; frame <= data.Length - blockAlign; frame += blockAlign)
        {
            for (int channel = 0; channel < format.Channels; channel++)
            {
                float sample = format.Read(data, frame + channel * format.SampleBytes);
                float low = bassState[channel] += bassCoefficient * (sample - bassState[channel]);
                float mid = (midState[channel] += midCoefficient * (sample - midState[channel])) - low;
                bassSquares += low * low;
                midSquares += mid * mid;
            }
            if (++frames == blockFrames)
                PublishLevel();
        }
    }

    private void PublishLevel()
    {
        int samples = frames * format.Channels;
        float bass = MathF.Max(0, MathF.Sqrt(bassSquares / samples) - .008f) * 3.6f;
        float mid = MathF.Max(0, MathF.Sqrt(midSquares / samples) - .011f) * 5.2f;
        smoothBass += (bass - smoothBass) * (bass >= smoothBass ? .9f : .27f);
        smoothMid += (mid - smoothMid) * (mid >= smoothMid ? .94f : .36f);
        int large = (int)(255 * smoothBass / (1 + smoothBass));
        int small = (int)(255 * smoothMid / (1 + smoothMid));
        Volatile.Write(ref intensity, large | (small << 8));
        Volatile.Write(ref lastLevel, Environment.TickCount64);
        frames = 0;
        bassSquares = midSquares = 0;
    }

    public int ReadMotors(int strength)
    {
        // WASAPI stops producing packets when nothing is playing.
        if (Environment.TickCount64 - Volatile.Read(ref lastLevel) > 85)
            return 0;
        int level = Volatile.Read(ref intensity);
        int large = (level & 255) * strength / 100;
        int small = (level >> 8) * strength / 100;
        return (large >= 4 ? large : 0) | ((small >= 4 ? small : 0) << 8);
    }

}
