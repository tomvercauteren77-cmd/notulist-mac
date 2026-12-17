using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using PortAudioSharp;
using PaStream = PortAudioSharp.Stream;

namespace Notulist;

/// <summary>
/// PortAudio (Core Audio op de Mac) eenmalig opstarten. De apparatenlijst ververst PortAudio alleen bij een nieuwe
/// start; dat kan alleen als er geen opname of afspelen loopt.
/// </summary>
public static class Pa
{
    static readonly object L = new();
    static bool _init;
    static int _open;

    public static void Ensure()
    {
        lock (L)
        {
            if (_init) return;
            PortAudio.LoadNativeLibrary();
            PortAudio.Initialize();
            _init = true;
        }
    }

    /// <summary>Opnieuw starten om nieuw aangesloten microfoons te zien (alleen als er niets open staat).</summary>
    public static void Refresh()
    {
        lock (L)
        {
            if (_init && _open == 0)
            {
                try { PortAudio.Terminate(); } catch { }
                _init = false;
            }
        }
        Ensure();
    }

    internal static void Opened() { lock (L) _open++; }
    internal static void Closed() { lock (L) _open = Math.Max(0, _open - 1); }

    /// <summary>Alleen de apparaten van de standaard-host-API (op Windows anders elk apparaat vier keer: MME, DirectSound, …).</summary>
    internal static int DefaultHostApi()
    {
        var d = PortAudio.DefaultInputDevice;
        if (d == PortAudio.NoDevice) d = PortAudio.DefaultOutputDevice;
        return d == PortAudio.NoDevice ? -1 : PortAudio.GetDeviceInfo(d).hostApi;
    }
}

/// <summary>
/// Omzetten van de bronfrequentie van het apparaat (meestal 44,1 of 48 kHz) naar 16 kHz: eerst een voortschrijdend
/// gemiddelde tegen vervorming (aliasing), dan lineair interpoleren. Houdt zijn toestand bij tussen de buffers.
/// </summary>
public sealed class Resampler
{
    readonly double _step;
    readonly int _k;
    readonly float[] _hist;
    int _hi;
    double _sum, _t;
    float _last;

    public Resampler(double fromRate, double toRate = Util.SR)
    {
        _step = fromRate / toRate;
        _k = Math.Max(1, (int)Math.Round(fromRate / toRate));
        _hist = new float[_k];
    }

    public void Process(ReadOnlySpan<float> x, List<float> output)
    {
        foreach (var s in x)
        {
            _sum += s - _hist[_hi];
            _hist[_hi] = s;
            _hi = (_hi + 1) % _k;
            var cur = (float)(_sum / _k);
            while (_t < 1.0)
            {
                output.Add(_last + (cur - _last) * (float)_t);
                _t += _step;
            }
            _t -= 1.0;
            _last = cur;
        }
    }

    public static byte[] ToPcm16(List<float> f)
    {
        var b = new byte[f.Count * 2];
        for (int i = 0; i < f.Count; i++)
        {
            var v = (short)Math.Clamp(Math.Round(f[i] * 32767.0), short.MinValue, short.MaxValue);
            b[2 * i] = (byte)v;
            b[2 * i + 1] = (byte)(v >> 8);
        }
        return b;
    }
}

/// <summary>
/// Microfoon opnemen via PortAudio: op de eigen frequentie van het apparaat, omgezet naar 16 kHz mono 16-bit, in
/// stukken van ongeveer 100 ms. Eenmalig: één Start per object. De verwerking (onData) loopt op een eigen thread,
/// niet in de audiocallback, zodat schrijven naar schijf de opname nooit ophoudt.
/// </summary>
public sealed class Recorder
{
    /// <summary>Het standaardapparaat van het systeem (zoals ingesteld in Systeeminstellingen › Geluid).</summary>
    public const int WaveMapper = -1;

    public static List<(int Id, string Name)> ListDevices()
    {
        Pa.Refresh();
        var host = Pa.DefaultHostApi();
        var outl = new List<(int, string)>();
        for (int i = 0; i < PortAudio.DeviceCount; i++)
        {
            var d = PortAudio.GetDeviceInfo(i);
            if (d.maxInputChannels > 0 && (host < 0 || d.hostApi == host)) outl.Add((i, d.name));
        }
        return outl;
    }

    /// <summary>Gezet als de opname onderweg stopte door een fout van het apparaat (anders null).</summary>
    public string? Failure { get; private set; }

    readonly int _device;
    readonly Action<byte[]> _onData;
    readonly BlockingCollection<byte[]> _queue = new(new ConcurrentQueue<byte[]>(), 600);
    PaStream? _stream;
    PaStream.Callback? _cb;          // vasthouden: anders ruimt de garbage collector de callback op
    Thread? _worker;
    Resampler? _rs;
    readonly List<float> _out = new();
    int _started;

    public Recorder(int deviceId, Action<byte[]> onData)
    {
        _device = deviceId;
        _onData = onData;
    }

    public void Start()
    {
        if (Interlocked.Exchange(ref _started, 1) == 1)
            throw new InvalidOperationException("Deze Recorder is al gestart; maak voor een nieuwe opname een nieuwe Recorder.");
        Pa.Ensure();
        if (_device >= PortAudio.DeviceCount) throw new InvalidOperationException("Deze microfoon is er niet (meer); kies een andere.");
        var dev = _device >= 0 ? _device : PortAudio.DefaultInputDevice;
        if (dev == PortAudio.NoDevice) throw new InvalidOperationException("Geen microfoon gevonden.");
        var info = PortAudio.GetDeviceInfo(dev);
        if (info.maxInputChannels < 1) throw new InvalidOperationException($"{info.name} is geen microfoon.");
        var rate = info.defaultSampleRate > 0 ? info.defaultSampleRate : 48000;
        _rs = new Resampler(rate);
        var p = new StreamParameters
        {
            device = dev, channelCount = 1, sampleFormat = SampleFormat.Float32,
            suggestedLatency = info.defaultHighInputLatency, hostApiSpecificStreamInfo = IntPtr.Zero,
        };
        _cb = OnAudio;
        _worker = new Thread(Work) { IsBackground = true, Name = "opname" };
        _worker.Start();
        try
        {
            _stream = new PaStream(p, null, rate, (uint)(rate / 10), StreamFlags.ClipOff, _cb, null);
            _stream.Start();
            Pa.Opened();
        }
        catch (Exception e)
        {
            _queue.CompleteAdding();
            try { _stream?.Dispose(); } catch { }
            _stream = null;
            // op de Mac: zonder toestemming voor de microfoon geeft Core Audio een fout of alleen stilte
            throw new InvalidOperationException($"Microfoon {info.name} openen mislukt: {e.Message}. " +
                "Kijk na of Notulist de microfoon mag gebruiken (Systeeminstellingen › Privacy en beveiliging › Microfoon).");
        }
        Log.Write($"microfoon: {info.name}, {rate:0} Hz");
    }

    StreamCallbackResult OnAudio(IntPtr input, IntPtr output, uint frames, ref StreamCallbackTimeInfo time,
                                 StreamCallbackFlags flags, IntPtr user)
    {
        try
        {
            if (input == IntPtr.Zero || frames == 0) return StreamCallbackResult.Continue;
            var buf = new float[frames];
            Marshal.Copy(input, buf, 0, (int)frames);
            _out.Clear();
            _rs!.Process(buf, _out);
            if (_out.Count > 0) _queue.TryAdd(Resampler.ToPcm16(_out));
        }
        catch (Exception e) { Failure ??= e.Message; }
        return StreamCallbackResult.Continue;
    }

    void Work()
    {
        try
        {
            foreach (var b in _queue.GetConsumingEnumerable())
            {
                try { _onData(b); }
                catch (Exception e) { Log.Crash("opname verwerken", e); }
            }
        }
        catch (Exception e) { Log.Crash("opnamethread", e); }
    }

    public void Stop()
    {
        var s = _stream;
        _stream = null;
        if (s != null)
        {
            try { s.Stop(); } catch { }
            try { s.Dispose(); } catch { }
            Pa.Closed();
        }
        if (!_queue.IsAddingCompleted) _queue.CompleteAdding();
        _worker?.Join(3000);
    }
}

/// <summary>Een stuk opname afspelen (16 kHz mono PCM) op het standaardafspeelapparaat, om een passage na te luisteren.</summary>
public sealed class Player : IDisposable
{
    PaStream? _stream;
    PaStream.Callback? _cb;
    PaStream.FinishedCallback? _done;
    float[] _data = [];
    int _pos, _channels = 1;
    DateTime _started;
    volatile bool _playing;
    public double StartSeconds { get; private set; }
    public bool Playing => _playing;
    public double Position => StartSeconds + (Playing ? (DateTime.Now - _started).TotalSeconds : 0);
    public event Action? Stopped;

    public void Play(byte[] pcm, double startSeconds)
    {
        Stop();
        if (pcm.Length < 2) return;
        Pa.Ensure();
        var dev = PortAudio.DefaultOutputDevice;
        if (dev == PortAudio.NoDevice) throw new InvalidOperationException("Geen afspeelapparaat gevonden.");
        var info = PortAudio.GetDeviceInfo(dev);
        var rate = info.defaultSampleRate > 0 ? info.defaultSampleRate : 48000;
        _channels = Math.Clamp(info.maxOutputChannels, 1, 2);
        // 16 kHz → apparaatfrequentie, lineair
        var n = pcm.Length / 2;
        var outN = (int)(n * rate / Util.SR);
        var data = new float[outN];
        for (int i = 0; i < outN; i++)
        {
            var t = i * Util.SR / rate;
            var j = (int)t;
            var a = BitConverter.ToInt16(pcm, 2 * Math.Min(j, n - 1)) / 32768f;
            var b = BitConverter.ToInt16(pcm, 2 * Math.Min(j + 1, n - 1)) / 32768f;
            data[i] = a + (b - a) * (float)(t - j);
        }
        _data = data;
        _pos = 0;
        var p = new StreamParameters
        {
            device = dev, channelCount = _channels, sampleFormat = SampleFormat.Float32,
            suggestedLatency = info.defaultHighOutputLatency, hostApiSpecificStreamInfo = IntPtr.Zero,
        };
        _cb = OnAudio;
        var s = new PaStream(null, p, rate, 0, StreamFlags.ClipOff, _cb, null);
        _done = _ => Finished(s);
        s.SetFinishedCallback(_done);
        _stream = s;
        StartSeconds = startSeconds;
        _started = DateTime.Now;
        _playing = true;
        s.Start();
        Pa.Opened();
    }

    StreamCallbackResult OnAudio(IntPtr input, IntPtr output, uint frames, ref StreamCallbackTimeInfo time,
                                 StreamCallbackFlags flags, IntPtr user)
    {
        var outBuf = new float[frames * _channels];
        var left = _data.Length - _pos;
        var take = (int)Math.Min(frames, Math.Max(0, left));
        for (int i = 0; i < take; i++)
            for (int c = 0; c < _channels; c++) outBuf[i * _channels + c] = _data[_pos + i];
        _pos += take;
        Marshal.Copy(outBuf, 0, output, outBuf.Length);
        return _pos >= _data.Length ? StreamCallbackResult.Complete : StreamCallbackResult.Continue;
    }

    void Finished(PaStream s)
    {
        if (!ReferenceEquals(_stream, s)) return;
        _playing = false;
        // niet in de callback van PortAudio zelf sluiten
        ThreadPool.QueueUserWorkItem(_ =>
        {
            if (!ReferenceEquals(_stream, s)) return;
            _stream = null;
            try { s.Dispose(); } catch { }
            Pa.Closed();
            Stopped?.Invoke();
        });
    }

    public void Stop()
    {
        var s = _stream;
        _stream = null;
        _playing = false;
        if (s is null) return;
        try { s.Abort(); } catch { }
        try { s.Dispose(); } catch { }
        Pa.Closed();
        Stopped?.Invoke();
    }

    public void Dispose() => Stop();
}

/// <summary>
/// Computergeluid rechtstreeks opvangen kan op de Mac niet zonder extra stuurprogramma. Met BlackHole (gratis) en een
/// "Apparaat met meerdere uitvoerkanalen" kies je dat apparaat gewoon als microfoon. Deze klasse houdt de interface
/// gelijk met de Windows-versie.
/// </summary>
public sealed class SystemAudio : IDisposable
{
    public double MicMin { get; set; } = 0.004;
    public double LeakRatio { get; set; } = 0.25;
    public char? LastTag => null;
    public double LastSysLevel => 0;
    public int Start() => throw new PlatformNotSupportedException(
        "computergeluid opvangen kan op de Mac alleen via een apparaat zoals BlackHole; kies dat als microfoon");
    public byte[] MixInto(byte[] mic) => mic;
    public void Dispose() { }
}
