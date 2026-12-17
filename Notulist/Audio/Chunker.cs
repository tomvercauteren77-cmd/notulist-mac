using System.Text;
namespace Notulist;

/// <summary>Knipt de audiostroom op een stilte na minSec, uiterlijk na maxSec.</summary>
public sealed class Chunker
{
    const int Frame = 1600;
    readonly Action<int, double, byte[], bool, string?> _onChunk;
    readonly int _min, _max;
    readonly List<byte> _buf = new();
    readonly MemoryStream _parts = new();
    readonly List<(int Bytes, char Tag)> _tagQ = new();      // kanaal per binnengekomen stuk
    readonly StringBuilder _tags = new();                    // kanaal per 100 ms van het huidige stuk
    bool _anyTag;
    readonly Queue<byte[]> _recent = new();       // laatste 3 s, voor stemvoorbeelden
    readonly object _lock = new();
    int _len, _total, _seq, _silentRun, _speech;
    double _floor = 0.02;

    public double Level { get; private set; }

    /// <summary>Ondergrens voor "spraak" bij het knippen (na de microfoontest: tussen ruis en spraak in).</summary>
    public double MinLevel { get; set; } = 0.006;

    /// <param name="startSeq">eerste volgnummer (na een herstel: verder nummeren)</param>
    /// <param name="startSamples">al opgenomen tijd in monsters (na een herstel)</param>
    public Chunker(Action<int, double, byte[], bool, string?> onChunk, double minSec = 15, double maxSec = 30,
                   int startSeq = 0, int startSamples = 0)
    {
        _onChunk = onChunk;
        _seq = startSeq;
        _total = startSamples;
        _min = (int)(minSec * Util.SR);
        _max = (int)(maxSec * Util.SR);
    }

    /// <param name="tag">kanaal van dit stuk ('m', 's', 'b', '-'), of null als dat niet gekend is</param>
    public void Push(byte[] pcm, char? tag = null)
    {
        lock (_lock)
        {
            _buf.AddRange(pcm);
            _tagQ.Add((pcm.Length, tag ?? '?'));
            if (tag != null) _anyTag = true;
            while (_buf.Count >= Frame * 2)
            {
                var f = _buf.GetRange(0, Frame * 2).ToArray();
                _buf.RemoveRange(0, Frame * 2);
                OnFrame(f, TakeTag(Frame * 2));
            }
        }
    }

    /// <summary>Kanaal van het volgende frame: het kanaal van het binnengekomen stuk waar het frame begint.</summary>
    char TakeTag(int bytes)
    {
        char t = _tagQ.Count > 0 ? _tagQ[0].Tag : '?';
        while (bytes > 0 && _tagQ.Count > 0)
        {
            var (b, tg) = _tagQ[0];
            if (b > bytes) { _tagQ[0] = (b - bytes, tg); bytes = 0; }
            else { _tagQ.RemoveAt(0); bytes -= b; }
        }
        return t;
    }

    void OnFrame(byte[] f, char tag)
    {
        _tags.Append(tag);
        var r = Util.Rms(f);
        _floor = r < _floor ? r : _floor * 1.003 + 1e-6;
        var silent = r < Math.Max(MinLevel, _floor * 3);
        _silentRun = silent ? _silentRun + 1 : 0;
        if (!silent) _speech++;
        Level = r;
        _parts.Write(f);
        _recent.Enqueue(f);
        while (_recent.Count > 30) _recent.Dequeue();
        _len += Frame;
        if ((_len >= _min && _silentRun >= 4) || _len >= _max) Cut();
    }

    void Cut()
    {
        if (_len == 0) return;
        var pcm = _parts.ToArray();
        int seq = _seq++;
        double start = _total / (double)Util.SR;
        bool silent = _speech < 3;
        string? tags = _anyTag ? _tags.ToString() : null;
        _total += _len;
        _parts.SetLength(0);
        _tags.Clear();
        _len = 0;
        _speech = 0;
        _onChunk(seq, start, pcm, silent, tags);
    }

    public void Flush()
    {
        lock (_lock)
        {
            if (_buf.Count > 0)
            {
                var n = _buf.Count / 2 * 2;
                _parts.Write(_buf.GetRange(0, n).ToArray());
                _len += n / 2;
                if (n >= Frame) _tags.Append(TakeTag(n));
                _buf.Clear();
            }
            _tagQ.Clear();
            Cut();
        }
    }

    public byte[] RecentAudio(double seconds)
    {
        lock (_lock)
            return _recent.Skip(Math.Max(0, _recent.Count - (int)(seconds * 10))).SelectMany(x => x).ToArray();
    }

    public double Seconds
    {
        get { lock (_lock) return (_total + _len) / (double)Util.SR; }
    }
}
